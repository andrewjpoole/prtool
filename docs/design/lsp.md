# LSP: language-server facts for navigation and classification

Status: plan. Slices 0 (spike and async `/api/lsp` dispatch) and 1 (client, worktree, doctor; no routes or viewer yet) are done. Not regulatory guidance: outputs are review aids.

Exp 5 in `docs/PLAN.md` says "Roslyn on the head checkout". This plan generalises that to the Language Server Protocol so one client serves C# and TypeScript/JavaScript first and other languages later.

## Goals and non-goals

Goals
- Go to definition, find references, callers (incoming calls), implementations (including DI implementations), from any symbol in a code line, with a breadcrumb back.
- Later: LSP facts as inputs to change classification (Exp 2).
- Language-agnostic client; a language is a config entry plus a server.
- Local only, on a checkout of the PR head, for PRs the user chose to fetch.

Non-goals
- Editing, diagnostics, completion, code actions, formatting: the client never sends edits.
- Base-side semantics (see "Base side").
- Any remote or shared server, any cloud call, any LLM use inside prtool.
- Narrated debugging now (only the meeting point is noted below).
- Replacing rabbit holes (agent-made trails stay; see "Viewer UX").

## Architecture

- New project `PrTooling.Lsp` (no dependency on Cli or GitHub; depends on Core). Cli wires it. Reason: the JSON-RPC and process code is testable alone, and an architecture test can pin that it never references `System.Net.Http` (no network from the client).
- `LspClient`: JSON-RPC 2.0 over stdio (Content-Length framing), UTF-8. One reader loop, a pending-request table, per-request timeout and cancellation (`$/cancelRequest`). Requests used: `initialize`, `initialized`, `textDocument/definition`, `references`, `implementation`, `prepareCallHierarchy`, `callHierarchy/incomingCalls`, `outgoingCalls`, `textDocument/documentSymbol`, `hover` (optional), `shutdown`, `exit`. Server-to-client requests (`workspace/configuration`, `client/registerCapability`, `window/workDoneProgress/create`) get minimal answers; anything else gets MethodNotFound.
- `LspSession` = one server process per (PR, language). Lifecycle: start on first request, state machine Starting (indexing), Ready, Failed, Stopped. Idle timeout 10 minutes, then `shutdown`/`exit`, kill after 5 s. All sessions stop when `prtool serve` exits. `prtool remove` and `purge` stop the session first, then delete the worktree.
- Concurrency. `prtool serve` handles requests on one thread and `gh` calls already block up to 45 s. LSP must not ride that thread: a cold C# load can take minutes. Slice 0 added that dispatch change (done): after the usual Host, Origin and cookie guards, `/api/lsp/*` requests are handed to the thread pool and everything else stays on the request thread. POST guards will apply as for other POSTs when LSP POST routes arrive (the method check still admits only routes it knows). The client serialises its own writes; servers handle concurrent requests, but we cap in-flight requests per session at 4 and queue the rest. The viewer shows "indexing" from a status route and polls; it never holds a request open past 30 s.
- Secrets and data: the client passes only file URIs under the worktree. No prtool state, story, review or comment data is sent to a server.

## Servers

| Language | Recommendation | Alternatives | Why |
|---|---|---|---|
| C# | Roslyn language server (`Microsoft.CodeAnalysis.LanguageServer`, the server behind the C# Dev Kit) | csharp-ls, OmniSharp | See below |
| TS/JS | `typescript-language-server` over `typescript` (`tsserver`) | none needed | Standard, stdio, supports call hierarchy and implementation |

C# choice (slice 0 spike done, `docs/experiments/lsp-spike.md`; recommendation csharp-ls 0.28.0, to be confirmed):
- Roslyn LS: Microsoft-maintained, tracks the current SDK and C# version, supports implementations and multi-project solutions. The spike disproved call hierarchy support (none in 5.0.0-1 or 5.4.0-2) and showed a fixed ~500 ms on `references`. Cost: distributed as a NuGet package (per-RID), the protocol surface moves between releases, and it needs a matching .NET runtime.
- csharp-ls: small, a .NET global tool, simple to pin (`dotnet tool install --version`), built on Roslyn. Good fallback and a good first spike target because it is the easiest to install. Spike: supports call hierarchy, resolved all 21 sites natively including DI, about twice as fast to cold start (3 s against 6 s on this repo). Releases after 0.28.0 need .NET 11, so 0.28.0 is the newest that runs on SDK 10.
- OmniSharp: in maintenance; do not choose.
- Decision rule: spike both on the same 20 call sites (Exp 5's sample); pick Roslyn LS unless csharp-ls is within 20% on resolution and 2x faster to cold start. The client sees only LSP, so the choice is a config value.

Obtaining and pinning
- `prtool lsp doctor` (and a line in a future `prtool doctor`; there is no doctor command today) reports per language: server found, version, pinned version, runtime/SDK present, and the install hint. Read-only; it runs `<server> --version` style probes only.
- No auto-download. The user installs the server themselves (`dotnet tool install` or a documented NuGet extract; `npm ci` into a prtool-owned tools folder from a lockfile for TypeScript). prtool records an expected version and a SHA-256 of the server's entry assembly or package; a mismatch warns and requires an explicit `--allow-unpinned-lsp`.
- Server discovery order: `PRTOOL_LSP_<LANG>` absolute path, then the pinned tools folder. Never `PATH` lookup of a bare name (a checkout cannot plant one, but keep it exact).
- `global.json` in a PR's code can select a different .NET SDK and trigger an SDK download by the host's resolver. The session sets `DOTNET_ROLL_FORWARD` and runs with the SDK already installed, and `DOTNET_CLI_TELEMETRY_OPTOUT=1`; a `global.json` that requests a missing SDK makes the session fail with a clear message rather than download (see "Failure modes").

## Checkout and build

- The existing git cache in `.prtool/git` is a bare, blobless, depth-1 repository with lazy fetch disabled, so it holds no file contents. A worktree of the head needs blobs. Two options:
  - A. One extra, consent-gated fetch of the head tree's blobs into the same bare repo (`git fetch --depth=1` without the blob filter), then `git worktree add --detach`. Reuses the cache, costs network.
  - B. Reuse A's result only if the blobs are already present.
  - Recommendation: A, run only by an explicit `prtool lsp prepare <o/r#n>` (and the viewer's "Enable code navigation" button, which calls it after the warning). Needs new exact-shape entries in `GitArgumentPolicy` (fetch with no filter for the two known SHAs, `worktree add`/`remove` with fixed arguments, `checkout` forbidden to take paths from data). The closed-allowlist rule is kept.
- Worktree location: `.prtool/work/<o>/<r>/<n>/head/` (gitignored like `.prtool/git`), owner-only 0700. Throwaway: deleted by `prtool remove`, `purge` and a `prtool lsp clean`. Submodules are not initialised. Git LFS smudge is disabled; hooks path fixed to an empty directory (as the existing session does); no filters run (`core.fsmonitor`, `core.hooksPath`, `filter.*` neutralised via `-c`).
- Restore/build: C# needs `dotnet restore` (NuGet) for references to resolve; Roslyn LS runs restore itself when it opens a solution, which executes MSBuild targets and can run arbitrary code from the PR (custom targets, analyzers, source generators, `Directory.Build.*`, NuGet.config sources). TypeScript needs `node_modules` for types: `npm ci --ignore-scripts` only. Without it, JS still works for in-repo symbols; types from packages degrade.
- The dependency step is a separate, visible phase with its own warning and its own timeout (10 min), and it is the only phase that may touch the network (NuGet/npm registries). Language-server indexing itself runs with no network.
- Solution selection: prefer one `.sln`/`.slnx` at the repo root; otherwise the one containing the most changed projects; otherwise ask the user in the UI (list, no guessing). Open the solution, not loose files, so cross-project references resolve.

## Viewer-facing API

All under `/api/lsp/...`, same auth (cookie), Host/Origin checks and content-type rules as today; GETs only read, and every route is bound to a PR the server lists and a session it owns. Paths are validated with the existing path rule (no `..`, no backslash, no control chars) and must resolve inside the worktree after real-path resolution.

- `GET /api/lsp/<o>/<r>/<n>/status` -> `{ languages: [{ id, state: "off|preparing|indexing|ready|failed", message?, serverVersion? }], worktree: "absent|ready" }`
- `POST /api/lsp/<o>/<r>/<n>/prepare` (two-step like comment writes: preview returns what will run and the warning text, confirm carries a nonce) -> starts checkout, restore, server.
- `POST /api/lsp/<o>/<r>/<n>/query` body `{ kind: "definition|references|implementations|callers|callees", path, side: "head", line, col }` -> `{ symbol: { name, kind }, results: [{ path, line, col, endLine, endCol, preview, inDiff, kind?: "call|ref|def|impl" }], truncated, elapsedMs }`. One route with a `kind` keeps the allowlist small and testable. `callers` is incoming calls grouped by caller symbol.
- `POST /api/lsp/<o>/<r>/<n>/stop`.

Positions
- LSP uses 0-based line and a column in UTF-16 code units (the default `positionEncoding`; we do not negotiate UTF-8). The viewer's lines are 1-based and `web` strings are JS UTF-16, so the viewer sends `col` as a UTF-16 index into the line text it displays (0-based) and the server converts line by `-1`. The server never trusts the column: it re-reads the line from the worktree and checks the index is within it and not inside a surrogate pair.
- Tabs and the viewer's sanitisation (control and bidi characters replaced): the display may substitute characters. Substitutions are 1:1 UTF-16 units, so indexes are preserved; a test pins it. If a line contains a replaced character the server still uses worktree text, not the viewer's.
- Result ranges are converted back the same way, and each result gets `inDiff` by checking head hunks, so the viewer can jump inside the story (reusing `resolveBookmark`: hunk, reveal, whole, page).

Base side
- Only the head has a checkout. A click on a base (deleted/old) line returns `{ unsupported: "base-side" }` and the UI shows a disabled popover with the reason. We do not run a second server on the base (doubles cost and risk). Two cheap, honest helpers: (1) if the same symbol name exists at the mapped head line (via hunk line mapping), offer the head query; (2) for `references` from a head symbol, results in deleted code are not findable and the popover says so.
- Mapping rule: head line numbers are the viewer's `new` line numbers already, so no mapping is needed for head; base numbers are never sent.

## Viewer UX

- Tokens in code lines (Shiki output) become clickable when the language is `ready`. Click opens a small popover anchored at the token: Definition, References, Callers, Implementations (disabled with a reason when unsupported, e.g. callers on a field). While `indexing`, the popover says so and retries. Keyboard: `g d`, `g r`, `g i`, `g c` on the focused line's caret symbol; `Alt+Left` goes back.
- Results list in a side panel (reusing the bookmark panel layout): path, line, 1-line preview, a badge for "in this PR". Selecting one jumps using the same routine bookmarks use, including revealing lines outside hunks and the whole-file page for untouched files.
- Navigation trail: a stack of `{ path, side, line, col, symbol }` shown as a breadcrumb bar ("Start > Foo.Bar > IBaz.Run"). Back pops to the exact prior scroll position and line (store the scroll anchor line, not pixels). The trail lives in `history.state` so browser Back matches and links are shareable as URLs without LSP (they resolve to a path and line).
- Bookmarks: a trail stop can be bookmarked with one key; a bookmark never stores LSP data, only path/side/repo/from/to, so bookmarks stay valid with LSP off. "Save trail as bookmarks" is a later nicety.
- Rabbit holes: the LSP trail is the temporary, on-the-fly exploration that `rabbit-holes.md` explicitly deferred to Exp 5. "Save as rabbit hole" turns a trail into a `tour` through the existing `prtool rabbit-hole add` path (context files must be cached first; the viewer stays read-only, so the UI offers the CLI command to copy). The viewer still never fetches files from GitHub.
- A visible "code navigation: off / indexing / ready / failed" chip in the header. Off by default for every PR.

## Caching and invalidation

- In memory per session: results keyed by `(headSha, kind, path, line, col)`, LRU of 500, dropped on session stop. No persistent cache in the first slices (simple, and no stale answers).
- Invalidation is by head SHA: a new head means a new worktree and session (worktree path includes the SHA; the old one is removed after the new one is ready).
- Persistent facts for classification (later) go to `reviews/<o>/<r>/<n>/lsp-facts.json` (0600, atomic, keyed by headSha and server version), separate from snapshots and stories like comments are, so the retro-author honesty rule holds (facts derived from the head are allowed input; nothing from review threads or later commits).

## Classification signals (Exp 2, later)

Per changed hunk, extracted from the head worktree (and the base only where cheap, see below):
- Public/exported symbol with changed signature (parameter types, return type, visibility) from `documentSymbol` plus a diff of the declaration text.
- Caller count of a changed symbol (`incomingCalls`), and whether callers are in the PR, in tests only, or elsewhere.
- Rename detection: declaration text equal modulo identifier, plus `references` count equal before and after; with a rename, a hunk is "supporting" unless behaviour lines also changed.
- Interface implementation changed (impl count, DI registration touched).
- Dead or unreferenced new code (zero references outside itself).
- Base facts: compare against a declaration parse of the base text, not a base server. Syntax level only; flagged as weaker.

Evaluation: these become features for the deterministic rules first, then context for the agent. Measure on the Exp 2 labelled set: change in significant recall (must stay at least 95%), change in safely collapsed lines, and the rate at which an LSP fact flips a label (manually reviewed). A signal that flips no labels or adds a false "trivial" on a significant hunk is dropped.

## Narrated debugging (Exp 6), only the meeting point

DAP and LSP would meet on symbols: a DAP stack frame gives `(path, line, column)` and LSP turns it into a symbol, its definition, callers and the call chain, so a narration step can say "Run called from Handle via the DI implementation". Only the same session/worktree is reused (the test runs in that worktree). No design now; it inherits the same untrusted-code risk, and running a test is strictly worse than loading a solution.

## Security and safety

Loading a C# solution runs the PR's code: MSBuild targets, analyzers, source generators, NuGet restore scripts and package install logic. TypeScript is lower risk with `--ignore-scripts`, but the TypeScript server loads plugins named in `tsconfig.json` (`compilerOptions.plugins`): disabled via `--tsserver-path` with `pluginProbeLocations` empty and `tsserver` started with `--disableAutomaticTypingAcquisition` (no network typings). Treat both as running untrusted code. This is a local tool and the risk is the user's to accept, knowingly.

Controls
- Consent: off by default; only PRs the user fetched; a modal warning on first use per PR and a persisted, versioned acknowledgement in the review state: "Code navigation runs build tooling from this PR on your machine. The PR's code can run commands, read files your user can read and use your network. Only enable it for PRs you trust."
- Isolation, in order of practicality on macOS/Linux:
  1. Throwaway worktree, 0700, outside any real repository; the server's cwd is the worktree.
  2. Scrubbed environment: an allowlist (`PATH` minimal, `HOME` set to a per-session empty directory, `DOTNET_*`, `NUGET_PACKAGES` and `npm_config_cache` inside the session directory). No `GH_TOKEN`, `GITHUB_TOKEN`, cloud, SSH-agent or other `*_TOKEN`/`*_KEY` variables, and `gh`'s config is not reachable via `HOME`. Tested by a unit test that asserts the child environment.
  3. Timeouts and limits: restore 10 min, request 30 s, idle 10 min, at most one server per language per PR and 2 in total, output size caps, memory cap where available (`ulimit -v`/cgroups on Linux; macOS has no reliable memory cap).
  4. Network: indexing with no network where the OS supports it; restore needs NuGet/npm only. Practical options: (a) macOS `sandbox-exec` profile denying network after restore and denying writes outside the session dir and reads of `~/.ssh`, `~/.aws`, `~/.config/gh` (deprecated but working; fragile); (b) Linux `bwrap`/`unshare -n`; (c) run the whole thing in a container or VM (strongest, heaviest; the recommended mode for unfamiliar repos). The plan adopts (1)-(3) as required and (4) as best effort, reported honestly in status (`isolation: "env-scrub" | "sandbox-exec" | "bwrap" | "container"`).
  5. Read-only source: after `restore`, mount or chmod the worktree read-only where the server tolerates it (Roslyn writes `obj/`; so use a copy-on-write overlay or point `BaseIntermediateOutputPath` to the session dir via environment). Best effort; not a requirement.
- No auto network beyond restore; no download of servers; pinned server hash.
- Deny rules: agent permission deny rules stay (`fixtures/raw`, `.prtool`, `.env*`), and the worktree lives under `.prtool/`, so author agents cannot read it. prtool exposes no LSP output to the author agent.
- Telemetry: activity `prtool.lsp.request` with kind, language, elapsed, result count; never paths content or code.
- Untrusted output: server results (paths, previews, symbol names) are untrusted text: paths re-validated and kept inside the worktree, previews sanitised like all code text, counts capped (500 results, 300 chars per preview).

Residual risk (stated plainly): the env scrub and a worktree do not stop the PR's code from reading files the user can read or from using the network during restore. Without a sandbox or container, a hostile PR can exfiltrate anything your account can read. Mitigations reduce accident and casual attacks, not a determined one. For PRs from outside your trust boundary, use a container/VM or do not enable it.

`docs/safety.md` changes (applied in slice 1; "Code navigation (LSP)" there is the authority):
- New section "Code navigation (LSP)": the honest description above, the warning text, the isolation table, and the two new exceptions: "prtool may run a language server and build tooling on a local checkout" and "`git fetch` of file contents for one PR on request".
- "Hygiene": `.prtool/work/` is gitignored and removed by `purge`.
- "Context files": note that LSP results may point into files that are not cached; the viewer shows them only from the worktree and never sends them to the model.

## Failure modes

| Failure | Behaviour |
|---|---|
| Server not installed or wrong version | Status `failed` with the `lsp doctor` hint; popover disabled; nothing else affected |
| Crash or exit | Mark `failed`, surface last 20 stderr lines (sanitised), one automatic restart within 60 s, then stay failed until the user retries |
| Cold start slow (C# minutes) | `indexing` state with elapsed time; queries return 202 `indexing`; no blocking |
| Partial solution (some projects fail to restore/load) | Status `ready` with `partial: true` and the failing project list; results flagged "may be incomplete"; zero results never rendered as "no references", the popover says "none found (partial index)" |
| Missing SDK (`global.json`) or Node | Clear message naming the version; no download |
| Generated/unbuilt code (source generators, missing `obj/`) | Results may miss them; documented limit |
| Timeout | Request cancelled, popover shows timeout, session kept |
| Worktree deleted while running | Session stopped, status `off` |
| Large repo memory | Per-session cap where possible; idle timeout frees it |

## Testing strategy

Keep the count small (the user thinks there are too many).
- A fake LSP server (a tiny .NET console in the test project speaking canned JSON-RPC over stdio): initialise/shutdown, framing split across reads, timeout, cancel, crash, server-to-client requests, UTF-16 column conversion with a surrogate pair. About 8 unit tests in total for the client.
- API tests against the fake server: one per route shape, path escape refused, two-step prepare nonce, env scrubbing asserted. About 6.
- Real fixtures under `fixtures/synthetic/lsp/`: a tiny C# solution (interface, two implementations, a DI registration, a caller chain across two projects) and a tiny TS project (same shape). Expected results in a golden JSON. One integration test per language, tagged `Category=Lsp` and skipped unless the server is installed (so the default `dotnet test` stays fast, and CI runs the tagged job only on a schedule or when `src/PrTooling.Lsp/**` changes).
- Viewer: Vitest for the trail stack and position conversion; one Playwright spec for click, popover, jump, back (against the fake server). About 3 web tests.
- No test runs a real server against untrusted input.

## Phased delivery

Owners: Gimli backend, Legolas web, Samwise tests. Each slice is independently shippable and behind "off by default".

| # | Slice | Owner | Exit criteria | Measure |
|---|---|---|---|---|
| 0 (done) | Spike: Roslyn LS vs csharp-ls vs tsserver on the fixtures and one large real solution; async route dispatch; timing notes. Results: `docs/experiments/lsp-spike.md` (recommends csharp-ls 0.28.0, pending confirmation); `GET /api/lsp/status` stub answers off the request thread | Gimli | Cold start and per-request p50/p95 recorded in `docs/experiments/`; choice made | Exp 5 sample: resolved call sites of 20, at least 90% including DI; cold start under 3 min for the largest sample |
| 1 (done) | `PrTooling.Lsp` client + fake server + env scrub + worktree via new git shapes + `lsp doctor` + safety.md changes | Gimli, Samwise | Fake-server tests green; worktree created and removed by `remove`/`purge`; allowlist tests; safety.md merged | No change in existing test time; zero secrets in child env |
| 2 | `/api/lsp` status, prepare (two-step), query definition and references, for one language (C#) | Gimli | Routes covered; indexing, failed and partial states honest | Query p95 under 2 s warm |
| 3 | Viewer: chip, consent dialog, click popover, results panel, jump using `resolveBookmark`, trail and Back | Legolas, Samwise | Back returns to exact prior line 100% on the sample; keyboard path works | Time to follow a flow across 3 files, against manual search (user timing on 3 flows); Exp 5 success rule |
| 4 | Callers and implementations (DI), TypeScript server | Gimli, Legolas | DI implementations found on the fixture; TS fixture green | Exp 5 at least 90% of 20 call sites |
| 5 | Trail to bookmarks and to rabbit hole (CLI command), persistent facts store | Legolas, Gimli | Round trip validated by `prtool validate` | Count of trails saved; no failed validations |
| 6 | Classification signals (signature change, caller count, rename) as rule inputs | Gimli, Galadriel | Facts file produced per PR, deterministic | Exp 2: significant recall stays at least 95%, collapsed-lines gain, flipped-label review |

Delivery measures, only where meaningful: lead time per slice (aim one to three days), change failure rate (slices needing a fix commit within a week), and time-to-first-result for a PR (prepare to first answer). Stop rule: if slice 0 cold start is over 10 minutes on typical solutions or the sandbox cannot be made practical, stop at TypeScript plus a syntax-only C# fallback (tree-sitter or Roslyn syntax, no restore) and re-plan.

## Links to PLAN.md

- Exp 5 becomes "call-graph navigation via LSP (Roslyn LS or csharp-ls, tsserver)"; its spike is slice 0 here, its success rule is unchanged.
- Exp 2 gains an "LSP facts" stage after the deterministic rules (slice 6).
- Exp 6 is unchanged; the meeting point is described above.
- Rabbit holes: the on-the-fly exploration deferred there is the trail in this plan.

Proposed edits to `docs/PLAN.md` (not made):
1. Goal item 5 and Exp 5: replace "Roslyn on the head checkout" with "a language server (LSP) on a head worktree: Roslyn LS or csharp-ls for C#, typescript-language-server for TS/JS; see `docs/design/lsp.md`". Keep the success rule.
2. Current decisions: add "Code navigation runs build tooling from the PR locally: opt-in per PR, with a warning. See `docs/safety.md`."
3. Exp 2: add "Stage 2b: LSP facts (signature change, caller count, rename)".
4. Next, in order: add item "LSP slice 0 spike" after Exp 2 stage 1.
5. Open question 5: "How much isolation is enough for the PR's code (env scrub, sandbox, container)?"

## Decisions (user)

1. Fetching the head's file contents into the git cache is acceptable. Choosing call-graph navigation is treated as consent to that fetch, but the first-use warning about running the PR's build code still applies.
2. Minimum isolation for C#: a cleaned environment (no secrets or tokens inherited), timeouts and a warning. No required sandbox or container for the PoC. The residual risk stays written down in `docs/safety.md`.
3. Roslyn LS versus csharp-ls: a server extracted from NuGet is fine; a `dotnet tool` is also fine. Pick by the slice 0 spike.
4. Concurrent handling applies to `/api/lsp` only.
5. Head-only navigation for now; no base checkout.
6. JavaScript repos installed with `npm ci --ignore-scripts` may give degraded results. Best effort for the PoC.
7. The `Category=Lsp` tests run in CI, as their own job in parallel with the existing jobs so the pipeline's wall-clock time does not grow. Skip rather than fail if a server cannot be installed in CI.

## Slice 1 as built (deviations and findings)

- Project `src/PrTooling.Lsp` depends on Core only (architecture rule; no network types, a test checks the assembly references). The client, strict Content-Length framing, request timeouts with `$/cancelRequest`, crash detection, idle shutdown, UTF-16 position checks, `ProbeReadyAsync`, the environment builder and the pinned server registry live there. Worktree, restore and `prtool lsp doctor|prepare` are in `PrTooling.Cli` because they use the git and process wrappers.
- Deviation: the worktree is not a `git worktree add` on the blobless cache. Each head gets its own bare repository next to its checkout, `.prtool/work/<o>/<r>/<n>/<headSha>/{repo.git,head,session}`, filled by `git fetch --depth=1 <allowlisted url> <headSha>` (with blobs; the only call that downloads file contents) and `git checkout --detach --force` with `--work-tree`. Cleanup is one directory delete (`PrRemoval` with no-follow handles, or purge). Cost: the head is downloaded again (a depth-1 fetch, 1.3 s with checkout on this repository).
- Checkout runs with `GIT_CONFIG_GLOBAL`/`GIT_CONFIG_SYSTEM` pointed at the null device, so no user filter, LFS driver or hook applies; `core.symlinks=false` writes symlinks as plain text files; submodules are not initialised.
- Consent is a type: `WorktreeManager.CreateAsync` needs a `WorktreeConsent`; the only constructor path is `WorktreeConsent.Accepted()`, which the command calls after `--accept-risk`. Slice 2 must call it only after the viewer's consent step.
- Assumption disproved: none of the plan's. Found: restore with an empty NuGet cache is cheap on this repository (5.3 s); the larger cost is the server loading the solution (cold start in the spike).
- Roslyn LS stays an optional registry entry (not required by `lsp doctor`); pins cover only the osx-arm64 build.
