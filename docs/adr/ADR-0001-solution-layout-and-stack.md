# ADR-0001: Solution layout and technology stack

- Status: Proposed (Gandalf, 2026-12-09; revised by Bilbo, 2026-12-09, to clear Elrond's review and record the user's answers to Q2, Q3, Q4 and Q5; revised again by Gimli, 2026-12-09, to clear Elrond's re-review RR1 and RR5 and adopt advisories A3, A4 and A7; revised by Bilbo, 2026-12-10, for the public repository: local configuration file in §2.1, no in-code allowlist defaults; revised by Gandalf, 2026-12-10, to clear Faramir's WI-00 BLOCK and Elrond's WI-00 REJECT: configuration location rule, file checks, closed key set and distinct test values in §2.1). Becomes Accepted when Elrond has re-reviewed it and the user has answered the remaining open questions in section 9 (Q1, Q6, Q7), or accepted the defaults.
- Scope: M0 and the layout that later milestones build on. Anything outside M0 is listed under "Deferred".
- Binding inputs: `docs/PLAN.md` §3 (stack decisions), §4 (foundation), §8 (cross-cutting); user directive 2026-12-09 (two viewers, React and Blazor, over one UI-agnostic API). Security inputs: `docs/security/threat-model.md` and `docs/security/redaction-spec.md` (Faramir).

## 1. Context

We need a .NET codebase that:

1. Holds a producer-agnostic `PrStory` contract (`docs/schema/`) and a validator that enforces coverage and link rules.
2. Gets PR data through the `gh` CLI only and keeps the snapshot split between what the author can see and what only evaluation can see, so evaluation data cannot reach the retro-author by accident.
3. Calls an LLM through the user's approved LLM gateway (for example a LiteLLM proxy; host allowlisted in the local `prtool.local.json`, §2.1), reusing the user's Claude Code configuration (section 9, Q3), with caching, cost logging and redacted capture, and never hardcodes, logs or stores credentials.
4. Can serve two viewers later (React and Blazor) from one API, so all meaningful logic lives in Core and the API, not in either front end.

## 2. Decision: solution layout

```
global.json                      SDK pin (section 3)
Directory.Build.props            shared MSBuild settings (section 5)
Directory.Packages.props         Central Package Management (section 5)
.editorconfig                    style and analyser severities; enforced by `dotnet format`
PrTooling.sln (or .slnx)         see open question Q6
src/
  PrTooling.Core/                M0. Pure, no I/O, no package deps beyond the BCL.
                                 PrStory + ReviewState types, Anchor + pr:// URI, IntervalSet,
                                 unified-diff parser + hunk model + HunkRef, story validator,
                                 canonical JSON serialisation (System.Text.Json source-gen).
  PrTooling.Redaction/           M0. Pure, BCL only. Redactor per docs/security/redaction-spec.md:
                                 RedactedText (constructible only here), RedactionRecord,
                                 SecretFinding, detectors, placeholder/HMAC, policy version.
                                 The installation key is passed in as bytes; loading it is I/O
                                 and happens in the host.
  PrTooling.GitHub/              M0. Read-only gh CLI process wrapper (argument lists, no shell,
                                 subcommand + GET-only allowlist, repo allowlist), PR fetch,
                                 `gh auth status` startup check. Read-only git fallback for
                                 truncated diffs (empty bare repo plus a --depth=1 fetch of the
                                 merge-base and head commits into .prtool/git/; never clone,
                                 never push; section 9, Q5).
  PrTooling.Store/               M0. Snapshot store: author-visible snapshot types and reader,
                                 snapshot writer. Filesystem (JSON + raw files).
  PrTooling.Store.Evaluation/    M0. Evaluation-only snapshot types and reader (reviews, inline
                                 comments, issue comments, post-review commits). Separate
                                 assembly so the boundary is enforced by references (section 4).
  PrTooling.Llm/                 M0. BCL-only LLM client (section 5) over the LiteLLM gateway:
                                 config from ANTHROPIC_* environment variables (HTTPS + host
                                 allowlist), retry/timeout, response cache,
                                 token/cost logging, egress audit, redacted capture, endpoint
                                 startup check. Public API accepts RedactedText only.
  PrTooling.Cli/                 M0. `prtool` host: check, fetch, validate, story baseline,
                                 llm ping. Composition root and OpenTelemetry wiring.
  PrTooling.Analysis/            Deferred (M1 heuristics classifier, M4 Roslyn). Not created in M0.
  PrTooling.Authoring/           Deferred (M1 retro-author). Not created in M0.
  PrTooling.Scoring/             Deferred (M1). Deterministic scoring against eval-only data. The
                                 primary metric. No LLM.
  PrTooling.Scoring.Judge/       Deferred (M1). LLM judge that interprets human reviewer comments
                                 (user-approved, O-4). Scores reported separately and labelled.
  PrTooling.Web.Api/             Deferred (M1). ASP.NET Core API. The only thing viewers talk to.
  PrTooling.Web.React/           Deferred (M1). React SPA, no domain logic.
  PrTooling.Web.Blazor/          Deferred (M1). Blazor front end, no domain logic.
tests/
  PrTooling.Core.Tests/          unit, property (CsCheck), validator data-driven cases, round-trip
  PrTooling.Redaction.Tests/     detector cases, line-preservation/idempotence properties, fuzz, canaries
  PrTooling.GitHub.Tests/        process wrapper against a fake runner; no live gh in CI
  PrTooling.Store.Tests/         snapshot layout, path-safety, type split
  PrTooling.Llm.Tests/           client against a fake HTTP handler; no live LLM in CI
  PrTooling.Cli.Tests/           command parsing, exit codes, error messages
  PrTooling.Architecture.Tests/  assembly-reference rules (section 4)
docs/
  PLAN.md  M0-plan.md  adr/  schema/  experiments/
  private/                       benchmark specifics (repository, PR list, gateway host).
                                 Gitignored. Never committed (§2.1).
prtool.example.json              committed template for the local configuration (§2.1).
prtool.local.json                local configuration: repository and LLM host allowlists.
                                 Gitignored. Never committed (§2.1).
fixtures/synthetic/              committed SYNTHETIC fixtures only (hand-written diffs, stories,
                                 validator cases). The only committable folder under fixtures/.
fixtures/raw/                    real PR snapshots. Gitignored. Never committed. Local only. 0700/0600.
.prtool/                         local tool state: cache/, debug/, audit/egress.jsonl, traces/,
                                 stories/, git/ (bare repos holding the two fetched commits
                                 for the diff fallback), redaction.key (file-backed key
                                 provider in Cli, M0-plan WI-07s), denylist.txt.
                                 Gitignored. 0700/0600.
```

Changes from PLAN §4.1, and why:

| Change | Reason |
|---|---|
| Diff parser and hunk model move from Analysis to Core | The validator needs the parsed diff to check coverage, and Core must stay pure. Diff parsing is a pure function (text in, model out). Analysis keeps the classifier and Roslyn, which have heavy dependencies. |
| `PrTooling.Web` becomes `Web.Api` + `Web.React` + `Web.Blazor` | User directive 2026-12-09. The API owns the contract that both viewers use. |
| New `PrTooling.Store.Evaluation` assembly | Makes the author-visible / evaluation-only split a compile-time boundary, not a naming convention. |
| New `PrTooling.Architecture.Tests` | Enforces the dependency rules in section 4 on every push. |
| `fixtures/synthetic/` (committed) is separate from `fixtures/raw/` (private, gitignored, default-deny per Faramir's `.gitignore`) | CI cannot see the private snapshots, so tests that must run in CI use synthetic data only. Golden tests over real snapshots run locally only. |
| Snapshot path is `fixtures/raw/<owner>/<repo>/<number>/` with `author-visible/` and `eval-only/` subfolders, plus `manifest.json` and `security-findings.json` | Adds the owner so paths cannot collide, and gives the type split a physical boundary (threat model T-EV-1; `docs/M0-plan.md` WI-06). |
| Scoring is two projects: `PrTooling.Scoring` (deterministic) and `PrTooling.Scoring.Judge` (LLM judge) | The user approved an LLM judge over reviewer comments (threat model O-4) on condition that deterministic scoring stays the primary metric and judge scores are reported separately and labelled. Separate assemblies make "the deterministic score cannot call an LLM" a reference rule (section 4), not a convention. |
| New `PrTooling.Redaction` assembly instead of putting the redactor in Core (Faramir proposed Core) | `RedactedText` must be constructible only by the redactor. In its own assembly that is an `internal` constructor with a trust boundary of one small project. In Core, every Core type could construct it. The redactor is still pure and BCL-only, as Faramir's spec requires. Cost: one more project. |

Trade-off: there are more projects than strictly needed. We accept this because each boundary protects an invariant (no I/O in Core, no evaluation data reaching the retro-author, no logic in viewers), and projects that are not needed yet are not created until their milestone.

### 2.1 Local configuration (user decision 2026-12-10)

The repository is public, so the code and tracked files name no benchmark repository and no gateway host. The two allowlists come from a local file instead:

- `prtool.local.json` in the **prtool solution root** (location rule below). It is gitignored and never committed.
- `prtool.example.json` is committed. It shows the shape with placeholder values only:

  ```json
  {
    "allowedRepositories": ["your-org/your-repo"],
    "llm": {
      "allowedHosts": ["llm-gateway.example.com"]
    }
  }
  ```

- `allowedRepositories` is the repository allowlist for the read-only gh wrapper and the git fallback (`PrTooling.GitHub`). `llm.allowedHosts` is the host allowlist for `ANTHROPIC_BASE_URL` (`PrTooling.Llm`).
- **There are no defaults in code**, and no environment variable can set or extend either list (T-CR-4).
- **The key set is closed:** `allowedRepositories` and `llm.allowedHosts` only. The model is not a configuration key; it comes from the process environment (section 9, Q4). An unknown key is an error, so a typo cannot silently drop a control.
- **Location rule (Gandalf, 2026-12-10; threat model T-CR-8).** The file is a trust anchor: it decides where prtool may send data. So prtool never looks for it in the current directory, and never asks git where the repository root is. Either lookup would let a benchmark checkout (the git fallback store, or a later Exp 5/6 head checkout) plant its own `prtool.local.json` and widen both allowlists just because prtool ran inside it. The path is resolved in this order:
  1. `--config <path>`, if given. This is explicit user intent; a relative path is resolved against the current directory.
  2. Otherwise `prtool.local.json` in the **prtool solution root**: the nearest directory at or above the running assembly's directory (`AppContext.BaseDirectory`) that contains `PrTooling.slnx`. This is the prtool checkout the user built from, not the repository being reviewed.
  3. Otherwise (for example a published binary with no solution above it) there is no default: the command fails closed and asks for `--config`.
  No environment variable can name the file (an environment variable is the same injection route that T-CR-4 closes for the host list).
- **File checks**, applied to whichever path the rule selects, before parsing: refuse a path that has a directory named `fixtures` or `.prtool` anywhere in its fully resolved form (where real snapshots and benchmark git objects live); refuse a file that is a symbolic link; on Unix, refuse a file that the group or other users can write. On Windows the mode check is skipped, which is a recorded residual (T-CR-8).
- **Visibility:** every command that uses an allowlist prints one line to stderr before its first gh, git or LLM call, giving the config file path, its SHA-256 and the values of the keys that command uses. Repository names and hostnames are not secret. The egress audit (M0-plan WI-09) records the file's SHA-256 with each LLM call.
- **Fail closed:** a missing or unreadable file, a file refused by the location rule or file checks, malformed JSON, an unknown key, a missing or empty list, an invalid entry (not a valid `owner/repo`, or not a bare hostname: no scheme, path, port or whitespace), or a value left as the template placeholder (`your-org/your-repo`, `llm-gateway.example.com`) stops the command before any gh, git or LLM call, with one actionable line that names the file and key and points to `prtool.example.json` (exit code 2). A command checks only the keys it needs (`fetch` needs `allowedRepositories`; `llm ping` needs `llm.allowedHosts`).
- **Ownership and test seam:** the loader is delivered in M0-plan WI-05. It lives in `PrTooling.Cli`, which loads the file and passes the values to `PrTooling.GitHub` and `PrTooling.Llm` as options, so neither library reads files. The loader takes the start directory for the solution-root search and the optional `--config` value as inputs. Production passes `AppContext.BaseDirectory`; tests pass a temporary directory. The loader has no current-directory input, so tests can plant a file in a fake checkout and prove it is ignored.
- Only the source of the values changes. The controls are unchanged: HTTPS only (plain HTTP for loopback only), host allowlist, redirects to other hosts refused, read-only gh and git limited to the allowlisted repositories.
- Tests and goldens use synthetic values (`example-org/example-repo`, `gateway.example.net`) and `fixtures/synthetic/` only. They are deliberately different from the template placeholders, which the loader rejects.

## 3. Decision: target framework and SDK

- Target `net10.0` (LTS). It is the boring choice: supported until Nov 2028, with stable System.CommandLine 2.x, Microsoft.Extensions.AI and xUnit v3 support.
- `global.json` pins an exact `10.0.x` SDK version with `"rollForward": "latestPatch"`. Gimli sets the exact version from the SDK installed on the user's machine (`dotnet --list-sdks`) and CI installs that version via `global-json-file`.
- C# `LangVersion` stays at the SDK default. `Nullable` is enabled. `ImplicitUsings` is enabled.
- Open question Q1: .NET 11 (STS, Nov 2026) is also available. We stay on 10 unless the user wants 11 features.

## 4. Decision: dependency rules (enforced by PrTooling.Architecture.Tests)

| Project | May reference | Must NOT reference |
|---|---|---|
| Core | BCL only | anything else in the solution; any I/O-bearing package |
| Redaction | BCL only | anything else in the solution. `InternalsVisibleTo` only its own test project. |
| GitHub | Core, Redaction (fetch-time scan) | Llm, Store.Evaluation |
| Store | Core, Redaction (finding types) | Store.Evaluation, Llm, GitHub |
| Store.Evaluation | Core, Store | Llm, Redaction |
| Llm | Core, Redaction | Store, Store.Evaluation, GitHub. No public member of Llm accepts `string` prompt content (only `RedactedText`). |
| Cli | all of the above | (composition root) |
| Authoring (M1) | Core, Store, Llm, Redaction | **Store.Evaluation** (this is the leak guard), **Scoring.Judge**, Scoring, GitHub |
| Web.Api (M1) | Core, Store, (Analysis) | Store.Evaluation unless an evaluation endpoint is explicitly agreed; **Scoring.Judge** |
| Scoring (M1, deterministic, primary metric) | Core, Store, Store.Evaluation | **Llm**, **Scoring.Judge**, GitHub. The deterministic score never depends on a model. |
| Scoring.Judge (M1, LLM judge, user-approved O-4) | Core, Store, Store.Evaluation, Redaction, Llm | Authoring, Web.Api, Scoring, GitHub. Referenced only by Cli. It sends only `RedactedText` (reviewer comments and story text pass through the redactor, E2), because the Llm public API accepts nothing else. Its output is labelled as LLM-judge output and reported separately from the deterministic score, never merged into it. |
| Web.React / Web.Blazor (M1) | Web.Api over HTTP only | any `src/` .NET project directly (the Blazor project uses an HTTP client too, so the comparison is fair) |

The tests check this by reflecting over `Assembly.GetReferencedAssemblies()`. We add no extra package for it. The leak-guard rules (nothing author-facing reaches `Store.Evaluation` or `Scoring.Judge`, and `Scoring` never reaches `Llm`) are checked over the transitive closure of solution references, not only direct references. They also check that Core references no `System.Net.*` or `System.IO.FileSystem`-using types where practical. This is best effort; code review stays the backstop.

## 5. Decision: build hygiene and packages

Build hygiene (Directory.Build.props):

- `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`, `Deterministic=true`, `ContinuousIntegrationBuild=true` in CI.
- `ManagePackageVersionsCentrally=true` (Central Package Management). Package versions live only in `Directory.Packages.props`. `CentralPackageTransitivePinningEnabled=true`.
- `RestorePackagesWithLockFile=true`. Every project commits `packages.lock.json`. CI restores with `--locked-mode`.
- NuGet audit on (`NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=low`). Vulnerable packages fail the build in CI.
- A `nuget.config` with `<clear/>` and nuget.org only, plus package source mapping. This prevents dependency confusion.

Packages (versions are pinned by Gimli at scaffold time to the latest stable releases; this ADR picks the libraries, not the versions):

| Purpose | Package(s) | Why / alternatives rejected |
|---|---|---|
| LLM client | **None (BCL only)**: `HttpClient` over `SocketsHttpHandler` and `System.Text.Json`. The public `PrTooling.Llm.LlmClient` takes prompt content only as `RedactedText`; an internal adapter speaks the gateway's format (Anthropic Messages shipped in WI-08; Galadriel confirms the gateway's format in WI-08 (d)). | Amended 2026-12-11 (Gandalf ruling on the WI-08 deviation; was `Microsoft.Extensions.AI` behind `IChatClient`). **Deliberate departure from PLAN §4.3**, which asks for an "`IChatClient`-style" provider interface and to "prefer `Microsoft.Extensions.AI` abstractions"; PLAN.md is left as written, and the reasons and revisit trigger follow. `IChatClient` takes `ChatMessage` text as `string`, so a public `IChatClient` cannot carry the redaction-spec E2 type guarantee; it could only sit internal behind a `RedactedText` facade, and then its value is the middleware ecosystem, which M0 would not use: the cache needs our own key (T-EG-4), `UseOpenTelemetry()` puts content in spans if sensitive data is switched on, and a provider SDK brings its own retry and redirect handling. Decorators (cache, capture) wrap an internal interface extracted from `LlmClient`, never an `HttpMessageHandler`. Revisit (ADR amendment, `IChatClient` internal only) if M1 needs tool calls, streaming or `Microsoft.Extensions.AI.Evaluation` for the judge. Rejected: Semantic Kernel (more surface than we need). |
| HTTP resilience | **None (BCL only)**: `LlmClient`'s own attempt loop is the one retry layer | Amended 2026-12-11 (was `Microsoft.Extensions.Http.Resilience`). The standard pipeline retries POST and timeouts by default, and both would have to be switched off for T-EG-4 (a timed-out call may already be billed). The loop builds a fresh request per attempt, retries at most twice, and retries only a failure to connect and 408, 429, 503 and 529; a timeout, 502 and 504 are not retried. The primary handler does not retry and does not follow redirects. Nothing else may retry; adding a resilience handler or SDK policy needs an ADR amendment. |
| CLI | `System.CommandLine` (2.x stable) | First-party and now stable. Rejected: Spectre.Console.Cli (nicer output, but a second opinionated framework). |
| Hosting / DI / config / logging | `Microsoft.Extensions.Hosting` and friends | Gives the same composition model in the CLI now and in Web.Api later. |
| JSON | `System.Text.Json` with source generation | In the box. Fast. Lets us set strict `JsonUnmappedMemberHandling.Disallow`. |
| Telemetry | `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Exporter.Console` | PLAN §8: traces from day one. See section 6. |
| Unit tests | `xunit.v3` on Microsoft.Testing.Platform | Current xUnit. Runs with `dotnet test`. |
| Property tests | **`CsCheck`** | See section 7. |
| Golden / snapshot tests | `Verify.XunitV3` | Mature approval testing with readable diffs. |
| Assertions | xUnit `Assert` (plus Verify) | Rejected: FluentAssertions, whose v8+ licence is commercial. Shouldly is acceptable if the team wants fluent assertions. |
| JSON Schema validation (tests only) | `Corvus.Json.Validator` (Apache-2.0, supports draft 2020-12) or `JsonSchema.Net` | We use it only in tests, to prove that the C# serialiser's output conforms to `docs/schema/*.json`. **Licence check needed before adopting `JsonSchema.Net`**. I have not verified its current licensing terms. Prefer Corvus if in doubt. Open question Q7. |

Rejected for M0: SQLite. JSON sidecar files are enough for snapshots and stories, and they can be diffed. Revisit if Exp 3 (ReviewState) needs queries.

## 6. Decision: observability from day one

- Each library declares one `ActivitySource` and one `Meter`, named after its assembly (`PrTooling.GitHub`, `PrTooling.Llm`, ...). Libraries never configure exporters.
- `PrTooling.Cli` (and later `Web.Api`) is the only place that configures the OpenTelemetry SDK. By default it uses no exporter. `--otel console` writes to the console, and `OTEL_EXPORTER_OTLP_ENDPOINT` sends to a local collector (for example the Aspire dashboard). Traces can also be written as files under `.prtool/traces/`.
- Spans: `gh.invoke` (args with sensitive values redacted, exit code, duration), `snapshot.fetch`, `diff.parse`, `story.validate`, `llm.chat` (from `PrTooling.Llm`'s own `ActivitySource`: the `gen_ai.*` model and token tags `gen_ai.operation.name`, `gen_ai.system`, `gen_ai.request.model`, `gen_ai.response.model`, `gen_ai.usage.input_tokens` and `gen_ai.usage.output_tokens`, plus `http.response.status_code` of the last attempt, `prtool.llm.attempts` and, on failure, `error.type` (the failure kind); never the URL, headers, prompt or reply), `llm.probe` (the no-credential reachability check: `http.response.status_code` only), `llm.cache` (hit or miss).
- Metrics: `llm.tokens.input`, `llm.tokens.output`, `llm.cost` (tagged with model and prompt version), `gh.calls`.
- Telemetry must not carry prompt or response bodies, file contents, headers, tokens or keys (redaction-spec E5). Debug capture of prompts and responses is a separate, redacted, opt-in, local-only channel (`.prtool/debug/`). The egress audit (`.prtool/audit/egress.jsonl`: hashes and counts, no content) is also separate. Neither is telemetry.

## 7. Decision: property-testing library is CsCheck

| | CsCheck | FsCheck 3 |
|---|---|---|
| Language fit | C#-first API (`Gen.Int.Select(...)`, `Sample`) | F#-first. C# API exists, but generators and arbitraries feel foreign. It pulls in FSharp.Core. |
| Shrinking | Integrated, size-based shrinking that works through composed generators without hand-written shrinkers | Type-based shrinkers, often hand-written for custom types |
| Extras we will use | Seeds are printed on failure and can be pinned for regression. Built-in model-based and parallel testing helps with the IntervalSet and range re-mapping in Exp 3. | Mature, large community |
| Risk | Smaller community | Fewer C# examples |

We need custom generators for diffs, hunks, interval sets and whole `PrStory` documents. CsCheck makes these cheap to write and shrink, and the team works in C#. Failing seeds must be committed as regression cases.

## 8. Decision: CI shape

Decided (user, 2026-12-09, closes Q2): the repo will be hosted on GitHub with CI on GitHub Actions. No remote exists yet, so nothing in M0 acceptance may depend on GitHub-side features (push protection, branch protection) until it does.

- Trigger: every push and every pull request on all branches.
- One job on `ubuntu-latest`. Add a Windows leg only if path handling gives us trouble (snapshot paths are case-sensitive on Linux).
- Steps: checkout, then `actions/setup-dotnet` with `global-json-file`, then `dotnet restore --locked-mode`, `dotnet build --no-restore -c Release`, `dotnet test --no-build -c Release` (with TRX + coverage artefacts), and `dotnet format --verify-no-changes --no-restore`.
- Third-party actions are pinned by commit SHA. `permissions: contents: read`. No secrets, no `gh` auth, no LLM calls, and no access to `fixtures/raw/` in CI. Tests that need those are marked `[Trait("Category","LocalOnly")]` and skip themselves when their prerequisites are missing.
- Target: a green build in under 5 minutes, so small PRs stay cheap (DORA lead time and change failure rate).
- Secret scan (decided for M0, Bilbo 2026-12-09, implementing Elrond's R10; Faramir confirms in WI-15): **gitleaks**, run in CI and locally.
  - CI: a step runs the gitleaks CLI at a pinned version, downloaded with checksum verification (not `gitleaks-action`, which needs a licence key for organisation repositories and would put a secret into CI). It scans git history (`gitleaks git --redact`) and fails the build on any finding. The checkout step uses `fetch-depth: 0`; the default shallow checkout would let gitleaks see only the latest commit.
  - Locally: the same pinned version through a documented script, `gitleaks git --staged --redact` as an optional pre-commit hook and `gitleaks git --redact` before a push.
  - It scans git content only, never the working directory, so it never reads `fixtures/raw/` or `.prtool/`. `--redact` keeps matched values out of its output.
  - Configuration is `.gitleaks.toml` with the default rules. No allowlist entry may be added without Faramir's sign-off.
- Optional later: Dependabot or Renovate for NuGet and Actions; GitHub push protection once the remote exists.

## 9. Open questions (not guessed)

Still open:

- Q1. .NET 10 LTS (default) or .NET 11?
- Q6. `.sln` or `.slnx`? `.slnx` is the default for new solutions in recent SDKs. Gimli uses whatever `dotnet new sln` produces on the pinned SDK.
- Q7. JSON Schema validator licence (see section 5).

Closed by the user on 2026-12-09:

- Q2 (closed). Hosting is GitHub, with CI on GitHub Actions (section 8). There is no remote yet.
- Q3 (closed, user decision C). prtool reuses the user's Claude Code configuration, read from prtool's own process environment:
  - Base URL: `ANTHROPIC_BASE_URL`. It must be HTTPS and its host must be on the allowlist. The allowlist is `llm.allowedHosts` in the local `prtool.local.json` (§2.1). It has no default in code, a missing or empty list fails closed, and no environment variable can extend it (T-CR-4).
  - Auth: `ANTHROPIC_CUSTOM_HEADERS`. These header values are **credentials**. They are held in memory only, sent only on requests to the allowlisted host, and never logged, cached, put in spans, exceptions or debug captures, written to disk, or written to `.squad/`.
  - prtool reads only its own process environment and never parses Claude Code's, Copilot's or any other tool's settings files (decision "prtool reads only its own process environment", Gimli 2026-12-09, amending the "Egress and credential guardrails" decision). Changing that needs a new decision (T-CR-5).
  - The user supplies the `ANTHROPIC_*` values by running prtool from a Claude Code session, which passes them on to the commands it starts. `ANTHROPIC_CUSTOM_HEADERS` must never be put in a plaintext dotfile (`.zshrc`, `.bashrc`, `.profile`, `.env` or similar).
  - There is no fallback to `OPENAI_*` or other provider variables, because those could point at a direct provider (T-CR-4). The earlier `PRTOOL_LLM_*` proposal is withdrawn.
- Q4 (closed, user decision C). The model is taken from `ANTHROPIC_MODEL`, otherwise an `ANTHROPIC_DEFAULT_*_MODEL` value (Galadriel documents which tier prtool uses). Galadriel confirms in WI-08 whether the gateway serves an OpenAI-compatible endpoint or needs the Anthropic Messages format, and in WI-09 whether it returns a per-response cost header; without one, we keep a local price table.
- Q5 (closed, user decision E). When `gh pr diff` truncates or refuses a diff (expected for the largest benchmark PRs), `prtool fetch` falls back to read-only local git: an empty bare repository at `.prtool/git/<owner>/<repo>/` (gitignored, 0700), then `git fetch --depth=1 --filter=blob:none <allowlisted url> <mergeBaseSha> <headSha>`, then a local diff. The merge base comes from the gh compare call that fetch already makes. Nothing is cloned and no other history is fetched. The two fetched commit objects carry author and committer emails; they stay in `.prtool/git/` and are deleted by `prtool purge` (threat model §1.1, T-PII-2). Git access is read-only: `init --bare`, this one fetch and local reads only, never push; every invocation sets `-c core.hooksPath=<empty dir>`. The snapshot manifest records which method produced the diff (M0-plan WI-06, WI-07; threat model T-CR-7).

## 10. Deferred (not M0)

Analysis (heuristics classifier, Roslyn), Authoring (retro-author prompts), Scoring and Scoring.Judge, trace capture and its redaction (E6), Web.Api and both viewers, SQLite, ReviewState persistence and range re-mapping, DAP/trace capture, Aspire orchestration, GitHub write-back, VS Code extension spike.

## 11. Consequences

- Positive: invariants are enforced by the compiler and CI rather than by convention. The two-viewer comparison stays fair because neither viewer holds logic. The gateway format can be swapped (an internal adapter behind `LlmClient`).
- Negative: there are more projects and more ceremony (lock files, CPM) at the start. Gimli carries most of M0 (see the risk note in `docs/M0-plan.md`).
- Follow-ups: we will need ADR-0002 (viewer comparison criteria, M1) and an ADR on where `PrStory` lives in a real workflow (PLAN §11.2), plus the form-factor ADR (M5).
