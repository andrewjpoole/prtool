# evolved-pr-tooling: Experiment Plan

Status: draft v2 (2026-12-23), revised for the CLI-first design (ADR-0002). v1 was 2026-12-09. Written for hand-off to an implementing agent (Opus) working with the Squad team in `.squad/`.

This is the public, generic version of the plan. Private benchmark specifics (the benchmark repository and the chosen PRs) live in the local, untracked `docs/private/` folder (`docs/private/benchmark.md`); they are never committed.

## 1. Goal

Make PRs easier to understand, navigate and review with confidence. This is **not** a new PR description format. It is a set of review-time capabilities that today's flat file list / solution-tree view cannot provide:

1. **Story grouping**: related changes grouped into an ordered narrative (chapters), cutting across files and projects.
2. **Graph navigation**: dive down method call / reference chains with breadcrumbs and a back stack.
3. **Line-range review tracking**: record which line ranges were reviewed, not just whole files.
4. **Linkable comments**: comments that link to code anchors, groups and other comments, so an agent can lead a guided tour.
5. **Change classification**: significant / supporting / trivial (and finer classes).
6. **Narrated debugger walkthrough**: an agent explains a scenario step by step while a test is stepped through; variables and path through the code are visualised.

## 2. Key design constraint: who produces the metadata

In the target workflow, **the agent that wrote the change produces the review metadata as it works**, from the context that made the decisions (why this hunk exists, what is mechanical, what is the core change, which test proves it).

In these experiments we only have **already-merged PRs**. We therefore simulate the future with a **retro-author**: the engineer's approved agent (Claude Code or Copilot, the **host agent**), which calls `prtool` commands to read the PR's diff (as stable hunks), commits and description, and then writes the same metadata an authoring agent would. prtool itself has no LLM client (ADR-0002). This is a handicapped stand-in:

- It lacks the author's reasoning, so its output is a **lower bound** on quality.
- Commit history and the PR body are the closest proxy for author intent. Use them as inputs.
- Review comments and post-review fixup commits are **ground truth for evaluation only**. They must NOT reach the authoring session (information leak). The authoring session sees only prtool output, and deny rules enforce it (section 7, ADR-0002).

**Therefore the central artefact is a producer-agnostic contract, the `PrStory` document (section 4).** The viewer/tool consumes `PrStory`. A future authoring agent writes it directly; the host agent writes it for experiments, with `prtool validate` as its feedback loop. Never couple the tool to how the story was produced.

## 3. Decisions already made

| Decision | Choice |
|---|---|
| Core language | **.NET** (C#, current SDK pinned via `global.json`) |
| GitHub access | `gh` CLI; user authenticates at start (`gh auth status`; fail fast with a clear message). `gh` uses its own credential store: our process never reads or holds the gh token and never puts it on argv (threat model T-CR-1, T-CR-2; M0-plan WI-05) |
| Agent access | The engineer's approved Claude Code or Copilot calls `prtool` commands. prtool has no LLM client, holds no model credentials and makes no model calls (ADR-0002). **Assumption (the user's; the conditions in ADR-0002 must hold before real-PR runs):** if an engineer may view the PR and use `gh`, their approved agent may read it, in the engineer's own session. The authoring session has no `gh`; prtool does the fetch. Every result records the model and the instruction-file version. |
| UI form factor | Undecided. Start with local web UI; spike VS Code extension for Exp 5/6. Aspire is a candidate orchestrator for backend + test runner + debug-adapter host. |
| Benchmark repo | Your benchmark repository: a set of merged PRs you choose (see section 6). The repository is allowlisted in `prtool.local.json`; specifics live in `docs/private/benchmark.md`. |
| Team | Squad (`.squad/`), initialised with `--client claude`, no workflows |

## 4. Foundation: Exp 0, ingestion and the `PrStory` model

### 4.1 Solution layout (proposed)

```
src/
  PrTooling.Core/          domain model, PrStory schema, diff parser, hunk ids, validator, anchors, range arithmetic (no I/O)
  PrTooling.GitHub/        gh CLI wrapper: PR metadata, diff, file-at-sha, comments
  PrTooling.Analysis/      diff heuristics classifier, Roslyn symbol/call graph (deferred)
  PrTooling.Redaction/     merged redaction engine, dormant; may return as a filter in `fetch` (deferred)
  PrTooling.Store/         local persistence: author-visible and eval-only snapshots (JSON)
  PrTooling.Cli/           `prtool` commands (check, fetch, hunks, coverage, validate, story baseline, purge)
  PrTooling.Web.*/         ASP.NET Core API + viewers (ADR-0001), from M1
tests/
  PrTooling.*.Tests/
docs/
  PLAN.md  experiments/EXP-NN-*.md  candidate-prs.md  adr/
fixtures/                  cached PR snapshots (see 4.4), sanitised
```

Warning: your benchmark repository is likely private source. Fixtures stay local. Do not commit raw PR snapshots to a repo that will be shared; gitignore `fixtures/raw/` and commit only derived, non-sensitive outputs if agreed. Keep PII and secrets out of fixtures, and flag any secret seen in a diff immediately.

### 4.2 Core model (sketch)

```
PrRef        { Owner, Repo, Number, BaseSha, HeadSha }
Anchor       { PrRef, Path, Side (Base|Head), StartLine, EndLine, Symbol? }   // URI: pr://owner/repo/123@headsha/path#L10-L25
Change       { Id, Anchor, HunkRef, Kind (Add|Del|Mod|Move|Rename), Class, Tags[] }
ChangeClass  Significant | Supporting | Trivial   + Tags: rename, move, format, generated, lockfile, test-only, config, infra, docs, mechanical-refactor
Group        { Id, Title, Summary, Rationale, Order, ChangeIds[], ParentId? }  // a "chapter"
Comment      { Id, Author (human|agent:name), BodyMarkdown, Anchor?, Links[] }  // body may contain pr:// and comment:// links
Tour         { Id, Title, Steps[ { CommentId | Anchor | GroupId } ] }
ReviewState  { PrRef, Reviewer, ReviewedRanges: Map<(Path,Side), IntervalSet>, Notes }
PrStory      { SchemaVersion, PrRef, Producer { Kind: Author|RetroAuthor, Model, PromptVersion }, Groups[], Changes[], Comments[], Tours[] }
```

Rules:
- Every changed line in the diff must belong to exactly one `Change`, and every `Change` to at least one `Group` (or an explicit `Ungrouped` bucket). A validator enforces full coverage so nothing hides.
- `PrStory` is JSON with a published JSON Schema in `docs/schema/`. Version it.
- `ReviewState` is separate from `PrStory` (the story is the author's; review progress is the reviewer's) and keyed by `(PrRef.HeadSha)`.

### 4.3 Deliverables

- `prtool fetch <owner/repo#n>`: pulls metadata, unified diff, base/head file contents, commits, reviews, inline comments into a local snapshot.
- Diff parser + hunk model with stable `HunkRef`s.
- `PrStory` types, JSON Schema, validator (coverage rules above), round-trip tests.
- `prtool hunks --json`: the diff as hunks with stable ids (the agent's input). `prtool coverage`: which hunks a story leaves uncovered or double-covered. Both are deterministic and make no model call.
- Startup check: `gh auth status`. Clear errors, no stack traces for auth problems. There is no LLM startup check: prtool has no LLM client (ADR-0002).

### 4.4 Fixtures and snapshots

Snapshot each candidate PR once (`fixtures/raw/<owner>/<repo>/<n>/`: `pr.json`, `diff.patch`, `files/base|head/**` for touched files only, `commits.json`, `reviews.json`, `comments.json`). All experiments run against snapshots, not live GitHub, for determinism and speed. Split snapshot into **author-visible** (diff, commits, body) and **evaluation-only** (reviews, inline comments, later-fixup commits) at the type level so the retro-author cannot accidentally read the latter. The host agent has its own file and shell access, so the type split is not enough on its own: the leak rule in section 7 (deny rules, prtool-only session) closes that gap.

### 4.5 Exit criteria

`prtool fetch` works on all candidate PRs; every diff line maps to a `Change` (baseline story); `PrStory` schema validates; unit tests green; one benchmark PR taken end to end by the host agent: it reads `prtool hunks --json`, writes a story, and `prtool validate` and `prtool coverage` pass (Exp 1 on one PR).

## 5. Experiments

Each gets `docs/experiments/EXP-NN-<name>.md` with: hypothesis, method, inputs, metrics, success criteria, findings, decision. Time-box each. Record failures.

### Exp 1: Story grouping
- **Commands used:** `prtool fetch`, `hunks --json`, `validate`, `coverage`; the host agent writes the story.
- **Question:** Does an ordered narrative of related hunks beat file-tree and flat list?
- **Method:** The host agent (retro-author), reading `prtool hunks --json`, produces `Groups` (title, rationale, order, hunks), with large PRs handled hierarchically (themes, then chapters). Input: diff, commit messages, PR body, plus symbol context from Exp 5 spike if available. Group by intent (e.g. "new contract", "persistence", "wiring", "tests proving X") not by directory.
- **Viewer:** left rail of chapters with progress; centre diff showing only that chapter's hunks in narrative order; "other changes in these files" still reachable.
- **Metrics:** coverage (100% required); hunk-to-group coherence rated by the user on 1–5; time-to-understand on 3 PRs vs flat view (user self-timed); count of groups vs PR size; run-to-run stability.
- **Success:** user prefers grouped view on ≥ 4 of 6 PRs and rates coherence ≥ 4 on median.

### Exp 2: Change classification
- **Question:** Can we reliably tag Significant / Supporting / Trivial with useful tags?
- **Method:** Two layers. (a) Deterministic: whitespace-only, pure moves/renames (git rename detection plus content similarity), `using`/import-only, lockfiles, generated files, formatting/code-style churn, test-only, docs-only. (b) The host agent for the remainder, with a rubric in the instruction file; `prtool validate` checks the output. Output `Class` + `Tags` + one-line reason.
- **Ground truth:** user hand-labels ~200 hunks across 4 PRs (build a tiny labelling UI or CSV). Also weak signal: hunks that drew reviewer comments are likely Significant (use for evaluation only).
- **Metrics:** per-class precision/recall; **Significant recall is the key number** (missing a significant change is the dangerous failure; calling trivia significant is merely annoying). Percentage of diff lines collapsible as Trivial in the noisiest benchmark PRs (mechanical refactors, move/format churn).
- **Success:** Significant recall ≥ 95%; ≥ 60% of lines in those noisy PRs collapsed safely.

### Exp 3: Line-range review tracking
- **Question:** Is range-level tracking useful rather than tedious?
- **Method:** `IntervalSet` per file/side; mark by selecting lines, by "mark chapter reviewed", or by dwell/scroll (opt-in). Progress shown per group and per file. On new head SHA: re-map ranges through the diff-of-diffs (base-to-old-head vs base-to-new-head); invalidate ranges whose content changed, keep untouched ones.
- **Test with:** (via `prtool fetch` snapshots per commit) the benchmark PR with the longest commit history (ideally 20+ commits), by replaying its commit sequence as successive pushes.
- **Metrics:** correctness of range re-mapping (property tests on interval arithmetic and on re-mapping); user-reported friction; percent of "reviewed" state surviving a force-push/new commit.
- **Success:** zero false "still reviewed" on changed lines (hard requirement); re-map keeps > 90% of untouched ranges.

### Exp 4: Linkable comments and agent-led tours
- **Commands used:** `prtool validate` (link rules) while the host agent authors the tour.
- **Question:** Can an agent produce a guided tour of anchored, linked comments that a human can follow and branch from?
- **Method:** `pr://` anchor URIs and `comment://` links inside markdown; resolver; tour player (next / back / open in context). The host agent emits a `Tour` with ≥ 1 entry-point per PR. Reviewer can reply, which are `Comment`s with human author. Export to GitHub review comments is a stretch goal (a one-way, preview-first operation requiring explicit user confirmation, since it writes outward).
- **Metrics:** link resolution rate (100% required, validator rejects dangling links); user follows a tour end to end and reports whether they could explain the PR afterwards.
- **Success:** user can explain the PR's core change after the tour without opening other views, on ≥ 3 of 4 PRs.

### Exp 5: Call-graph navigation with breadcrumbs
- **Question:** Is jump-in / breadcrumb-out navigation good enough to follow a flow, and does it reduce lost-context moments?
- **Method:** Roslyn (`MSBuildWorkspace` on head checkout) to compute definitions, references, callers/callees, interface implementations (important for DI-heavy code, e.g. keyed DI registrations of one interface). Navigation stack with breadcrumbs and back/forward; changed vs unchanged nodes visually distinct; "show only changed callers" filter. Handle the realistic hard cases: DI-resolved interfaces, MediatR/handler patterns, async, minimal-API endpoints.
- **Commands:** analysis is exposed as `prtool` commands (for example `prtool callers`), so the host agent and the viewer share one implementation. No model call is involved.
- **Spike first (1 day):** answer "can Roslyn load these solutions headlessly and give callers within seconds?" before building UI.
- **Metrics:** index time; resolution accuracy on 20 hand-picked call sites; user-reported "lost" moments.
- **Success:** resolves ≥ 90% of sampled call sites including DI interface to implementation; back/breadcrumb always returns to the exact prior position.

### Exp 6: Narrated debugger walkthrough
- **Question:** Is an agent explaining a scenario while a test is stepped through meaningfully better than reading?
- **Method (staged):**
  1. **Capture-then-replay (do this first):** run one chosen test under `netcoredbg` via DAP (or a tracing harness) on the head checkout; record step events: file/line, stack, locals (bounded depth/size). Persist as a `Trace`.
  2. The host agent reads the trace plus the `PrStory` (through prtool commands), produces narration keyed to trace steps.
  3. Replay UI: step forward/back through the trace, narration alongside, variable panel with diffs between steps, path highlighted in the code view.
  4. **Live debugging** only if replay proves valuable.
- **Safety:** tests run locally against emulators only; never against real environments. Cap variable serialisation. Captured variables can hold secrets, so the trace redactor (redaction-spec E6) is a precondition of Exp 6 and returns with it, because the host agent will read the trace.
- **Candidate scenarios:** a happy-path and a failure-path integration/unit test from a benchmark PR with a behavioural change and failure paths, or one with an API contract change.
- **Success:** user rates the walkthrough as clearer than reading code for ≥ 2 of 3 scenarios; narration factual accuracy checked against trace (no claims unsupported by recorded values).

## 6. Candidate PRs (your benchmark repository, all merged)

Choose about ten merged PRs for diversity, and record the list (PR numbers, titles, sizes, review activity) in `docs/private/benchmark.md`, never in a tracked file. Cover these archetypes:

| Archetype | What to look for | Best for |
|---|---|---|
| Large mostly-mechanical refactor | Hundreds of files, mostly in one commit | Exp 2 (noise collapse), Exp 1 (hierarchical grouping) |
| Pure move/format noise | Type moves, code-style enforcement | Exp 2 stress test; control for "nothing significant" |
| Test restructure with rich review history | Many reviews, inline comments and commits (20+) | Exp 3 (commit replay), evaluation ground truth |
| Cross-layer feature, security-sensitive | Auth or credential handling across layers | Exp 1, 4, and a security-flavoured tour |
| API contract change | New or reshaped endpoint or payload | Exp 1, 4, Exp 6 scenario |
| Behavioural change with failure paths | Retries, dead-lettering, validation waits | **Exp 6 primary**, Exp 5 |
| Small refactor, DI wiring | An interface with several implementations | **Exp 5 primary** (interface to impl resolution) |
| Mid feature plus infra | App, infrastructure and test changes together | Exp 1, 2 (infra vs app vs test) |
| Small, subtle change | A few files where classification matters (e.g. perf) | Exp 2 calibration |
| Small follow-up PR | Builds on another candidate | Control: tooling must not add overhead on small PRs |

Selection notes:
- **Benchmark core (start with these 5):** one each of the large refactor, the test restructure with review history, the security-sensitive feature, the behavioural change, and the DI-wiring refactor. They cover noise, test-heavy, security feature, behavioural/debuggable, and call-graph-heavy.
- Hold one or two large feature PRs (100+ files) in reserve for scale testing.
- Exclude squad/docs/CI-only PRs from the core set; they are not representative code review. They could serve later as "non-code" controls.
- If PR bodies carry a machine-generated review summary block (for example Cursor Bugbot), strip it from the author-visible output of `prtool fetch`, as it is machine-generated review output and would bias results.
- PRs with human inline review comments: use these as **evaluation ground truth only**.

## 7. Retro-author protocol (the host agent as authoring agent)

The protocol lives in an **instruction file**, not in code: a Claude Code skill and the equivalent Copilot instructions (M0-plan WI-20), versioned in the repository. The instruction file's commit SHA is the prompt version.

1. **Inputs (author-visible only), obtained through prtool commands:** `prtool hunks --json` (hunks with stable ids), commit messages, PR title and body (Bugbot block stripped), file contents at head for touched files.
2. **Output:** a `PrStory` file (Groups, classes, comments, at least one Tour), written in a single agent session. `producer` records the model and the instruction-file version.
3. **Feedback loop:** run `prtool validate` and `prtool coverage`, read the violations, fix the story, repeat. Cap at a small fixed number of rounds (set in the instruction file), then stop and report the failure. A failure is a result.
4. **Leak rule (evaluation integrity).** The authoring session sees only prtool output. Reviews, inline comments and post-review commits are scoring-only (PLAN §2). Enforce it with an allowlist, not deny rules alone: the authoring session's Bash is limited to `prtool hunks`, `coverage` and `validate`, with a strict MCP configuration, a clean working directory, required Edit/Write denies on configuration files, and no Copilot until WI-20 shows an equivalent control. Stories live under `stories/`, outside any denied path. Scoring runs in a separate session by the engineer. See ADR-0002.
5. **Score** against evaluation-only data, outside the authoring session: do human review comments land on hunks the story marked Significant? Did any post-review fixup commit touch hunks the story marked Trivial (a miss)?
6. **Record** with each result: model, instruction-file SHA, number of validate rounds, and (if the agent reports it) tokens. We cannot cap or cache what the agent does, so cost and latency are recorded, not controlled.
7. **Re-run 3x per PR** to measure stability; instability is itself a finding. Compare reruns only with the same model and instruction-file SHA.

Be explicit in every write-up that retro-authored results understate what a true authoring agent can do, and that prompt, temperature and caching are outside our control.


## 8. Cross-cutting requirements

- **Security first, production mindset.** No secrets in code, config or fixtures; flag any hardcoded secret found in a diff immediately. prtool holds no model credentials. GitHub access only through `gh`, which keeps its own token (prtool never reads it). Model access is the engineer's approved agent: the assumption in section 3 (to confirm with security or compliance) and the leak rule in section 7 are the controls.
- **PII minimisation.** Benchmark PRs may contain customer-adjacent identifiers (client ids, tenant names, test data). Keep fixtures local, sanitise before sharing, and have a legitimate reason to hold any of it.
- **Agent usage.** prtool cannot meter it. Record model, instruction-file SHA and validate rounds per result; note tokens when the agent reports them.
- **Determinism.** Experiments run against snapshots, and hunk ids are stable. The agent's output is not deterministic: record model and instruction-file SHA, and re-run 3x.
- **Observability.** OpenTelemetry traces around fetch / validate / analysis steps from day one (cheap now, painful later).
- **Engineering metrics (DORA-minded).** Small PRs, CI on every push (build, test, format), trunk-based, one experiment per branch. Track lead time for each experiment from start to written finding.
- **FCA.** Nothing here is regulatory guidance. Outputs are review aids and must not be used as the sole control evidence for regulated change approval without the proper process.

## 9. Proposed Squad roster

Squad casts named agents on first run via the `squad` coordinator (`claude --agent squad --mcp-config .mcp.json`). Ask the coordinator to cast these base roles (see `squad roles`):

| Role | Owns |
|---|---|
| lead | Architecture, `PrStory` contract, experiment sequencing, ADRs |
| backend | Core, GitHub, Store, Roslyn analysis, debugger/DAP capture |
| ai | Retro-author instruction file (Claude Code skill and Copilot instructions), classifier rubric, narration, evaluation harness |
| fullstack | Web API + viewer UI (chapters, diff, breadcrumbs, tour player, range marking) |
| tester | Property tests for interval/range logic, validators, golden tests on snapshots |
| reviewer | Gate on every PR: security, secrets, coverage-rule integrity, "no leak of eval data to author" |
| security | Threat model for the CLI and host-agent boundary (leak rule, deny rules), debugger variable capture, and the redaction filter if it returns |
| docs | Experiment write-ups, ADRs, README |

Plus the built-ins Squad adds (Scribe, Ralph, RAI, Fact Checker). Fact Checker is particularly useful here: it can verify narration claims against traces (Exp 6) and story claims against the diff.

Routing sketch (add to `.squad/routing.md` after casting): schema/contract work to lead; GitHub/Roslyn/DAP and prtool commands to backend; the instruction file and evaluation to ai; UI to fullstack; any change touching fixtures, deny rules or the leak rule also to security.

## 10. Sequencing and milestones

| Milestone | Contents | Gate |
|---|---|---|
| M0 | Scaffold solution, CI, `PrStory` schema + validator, `prtool fetch`, `hunks`, `coverage`, snapshots of benchmark core, `gh` startup check, retro-author instruction file, Exp 1 on one benchmark PR end to end (M0-plan WI-07, WI-18 to WI-21) | exit criteria 4.5 |
| M1 | Exp 2 (heuristics first) then Exp 1 across the benchmark core, with the host agent authoring; minimal web viewer with chapters + collapsed trivia | go/no-go on grouping and classification |
| M2 | Exp 3 range tracking in viewer, replaying the long-history PR's commits | no false "reviewed" |
| M3 | Exp 4 anchors, linked comments, tour player | tour test on 4 PRs |
| M4 (parallel spikes from M1) | Exp 5 Roslyn spike then navigation UI; Exp 6 trace-capture spike | spike answers before UI investment |
| M5 | Exp 6 replay + narration; form-factor decision (web vs VS Code vs desktop) recorded as ADR | user decision |

Spikes for Exp 5 and 6 start early and in parallel, since they carry the most technical risk. Each should end with a written yes/no on feasibility.

## 11. Open questions for the user (decide as you go)

1. Viewer tech: Blazor (single-language .NET) vs React (richer diff/graph libraries, e.g. Monaco, React Flow)? Recommendation: React frontend over an ASP.NET Core API, reconsider if the team prefers all-.NET.
2. Where should the authoring agent's `PrStory` live in a real workflow: committed to the PR branch, PR comment/artifact, or a sidecar service? Affects review-state keying.
3. Is posting tours back to GitHub as review comments in scope, or viewer-only for now?
4. Which engineers in your organisation can be reviewers in a user study of the final tool (even n=3)?
5. Confirmation of the assumption in section 3, against the conditions in ADR-0002 (provider terms, approved gateway, no data-protection basis from view rights, gitleaks over the snapshot, no real customer data, and written confirmation from security or compliance or a named risk owner). Needed before runs on real PRs. If the answer is no, redaction (deferred, `docs/security/redaction-spec.md`) returns as a filter in `prtool fetch`.
6. Schema: `producer.redactionPolicyVersion` is required for `retroAuthor` producers, but redaction is deferred. Tracked as M0-plan WI-22: make it optional for `retroAuthor` in the next MINOR. Do not stamp a made-up version meanwhile; WI-19 (e) and WI-20 depend on WI-22.

## 12. Definition of done for the experiment phase

A written finding per experiment (hypothesis, evidence, decision: adopt / iterate / drop), a recorded form-factor ADR, a stable `PrStory` v1 schema that an authoring agent can target, and a demo walking one real benchmark PR end to end: chapters, collapsed trivia, a tour with linked comments, range-level progress, call-graph navigation, and (if it survives) one narrated trace.
