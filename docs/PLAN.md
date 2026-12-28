# evolved-pr-tooling: plan

A PoC. Decisions here are the current starting position and will change as we learn. Not regulatory guidance: outputs are review aids, not control evidence for regulated change approval.

## Goal

Make PRs easier to understand, navigate and review with confidence. Not a new PR description format. Review-time capabilities a flat file list cannot give:

1. Story grouping: related changes in an ordered narrative (chapters), across files.
2. Change classification: significant, supporting, trivial.
3. Line-range review tracking, not just whole files.
4. Linkable comments and agent-led tours.
5. Call-graph navigation with breadcrumbs.
6. A narrated debugger walkthrough of a test.

## Design

prtool is a CLI with no LLM client. The engineer's approved host agent (Claude Code or Copilot) is the retro-author: it reads the PR through prtool output, writes a `PrStory` file, and runs `prtool validate` (and coverage) as its feedback loop until the story is valid and covers the diff. The `PrStory` contract (`docs/schema/`) is the central artefact and is producer-agnostic. A future authoring agent writes it directly. The viewer reads it and never cares who produced it.

Why a retro-author: we only have merged PRs. The real author's reasoning is missing, so retro results are a lower bound. Review comments and later fixup commits are ground truth for scoring, so the retro-author is told not to read them. That is an instruction only, not enforced, and each result records that the agent had `gh` access. See `docs/safety.md`.

## Current decisions

- .NET (SDK pinned in `global.json`).
- GitHub access through the `gh` CLI only. prtool never holds the token.
- Local web UI first. VS Code extension is a later spike for Exp 5 and 6.
- CLI-first, no LLM client, no gateway, no credentials in prtool.
- Benchmark repo and PR list stay private (`docs/private/`, gitignored).
- Redaction dropped for the PoC. If it returns, it would be a new filter in `prtool fetch`.
- The PR body is passed through as fetched. No stripping of bot or AI text.
- Working team: Gandalf, Gimli, Galadriel, Legolas. Reviews are advisory.

## Experiments

Each gets a line in `docs/experiments/README.md`. Time-box each. Record failures.

**Exp 1, story grouping.** Does an ordered narrative of related hunks beat the file tree and flat list? The host agent groups hunks by intent (contract, persistence, wiring, tests), hierarchically for big PRs, shown as a chapter rail. Success: 100% hunk coverage, and the user prefers the grouped view on at least 4 of 6 PRs with median coherence of 4 out of 5.

**Exp 2, change classification.** Can we tag significant, supporting and trivial reliably? Deterministic rules first (whitespace, moves, renames, imports, lockfiles, generated, tests-only, docs-only), then the agent for the rest. Score against about 200 hand-labelled hunks. Success: significant recall of at least 95%, and at least 60% of lines in the noisy PRs safely collapsed.

**Exp 3, line-range review tracking.** Is range-level tracking useful rather than tedious? Interval sets per file and side. On a new head SHA, re-map through the diff-of-diffs and invalidate changed ranges. Test by replaying the commits of the longest-history PR. Success: zero false "still reviewed" on changed lines, and over 90% of untouched ranges kept.

**Exp 4, linkable comments and tours.** Can an agent produce a guided tour of anchored, linked comments a human can follow? `pr://` and `comment://` links, a resolver, a tour player. Success: every link resolves, and the user can explain the PR's core change after the tour on at least 3 of 4 PRs.

**Exp 5, call-graph navigation.** Is jump-in, breadcrumb-out navigation good enough to follow a flow? Roslyn on the head checkout: references, callers, interface implementations (DI). Spike first: can Roslyn load these solutions headlessly and answer in seconds? Success: at least 90% of 20 sampled call sites resolved including DI, and back always returns to the exact prior position.

**Exp 6, narrated debugger walkthrough.** Is an agent explaining a stepped test better than reading? Capture a trace of one test under `netcoredbg`, have the agent narrate keyed to steps, replay in the UI. Local emulators only. Success: clearer than reading on at least 2 of 3 scenarios, and no narration claim unsupported by the trace.

## Built so far

- `PrStory` types, JSON Schemas and examples (`docs/schema/`).
- Diff parser and stable hunk references.
- Validator with coverage and link rules, and `prtool validate`.
- Snapshot store: author-visible and evaluation-only partitions on disk.
- `gh` wrapper with fail-fast auth check. Read-only: `auth status`, `pr view` and `api` GET only. No `pr diff`.
- `prtool fetch`: merged. `gh` reads the PR metadata, commits, reviews and comments. The diff and the touched files come from a read-only git method (a bare repository holding only the merge base and head commits, depth 1), so there is one code path for every PR size. Checked on real PRs from 11 to 337 files: file counts match GitHub, re-runs are no-ops. On the 195-file PR the git diff and `gh pr diff` differ only in `index` lines and function-context text, which hunk refs and the fingerprint ignore, and git took 12 s against 117 s. Not yet run on real data: file exclusions.
- `prtool show --snapshot <dir> [--json]`: the PR title, body and pre-review commits, from the author-visible partition only.
- `prtool hunks --snapshot <dir> [--json] [--hunk <id>]`: the diff as units with stable ids, the agent's input.
- `prtool coverage --story <file> --snapshot <dir> [--json]`: uncovered and double-covered hunks, from the validator.
- `prtool story edit`: group and change-metadata edit operations (create, update, move, reorder, merge, split, delete, reclassify) over a valid story; writes a new validated file, never in place. See `docs/design/story-editing.md`.
- `prtool files fetch --snapshot <dir> [--repo owner/name [--ref <sha>]] <path>...` and `prtool files list`: context files (files the PR did not change, from any repository the signed-in `gh` user can read) cached in a separate `context/` partition of the snapshot, for rabbit-hole trails. Two exact `gh` read shapes are exempt from the repository allowlist; everything else keeps it. Text only, 1 MB per file, 200 files and 20 MB per snapshot, every read verified against an index. The validator's context lookup is wired into `validate`, `coverage`, `story edit` and `story render` (the viewer joins in the file-route slice). See `docs/design/rabbit-holes.md`.
- `prtool files show --snapshot <dir> --path <p> [--side head|base] [--repo owner/name --sha <sha>] [--lines a-b] [--max-lines N] [--json]`: a touched or cached context file as numbered, sanitised lines (400 per call by default), so an agent that cannot read the snapshot can choose anchor lines. Never fetches; line counting is the validator's rule.
- `prtool rabbit-hole add|remove|list`: agent-made rabbit holes (schema 1.2 tours) written through the `story edit` path (new validated file, never in place) with the new `addTour` and `removeTour` ops. `add` never fetches; an uncached context-file stop is refused with a hint to run `files fetch`. See `docs/design/rabbit-holes.md`.
- Range review marks: the viewer can mark and unmark a range of lines in a touched or cached context file as Reviewed. Stored as `reviewedRanges` (merged, capped, keyed by path, side, repo, sha) in the local review progress, independent of the hunk marks; `POST /api/review/<o>/<r>/<n>/ranges`. A derived covered view and re-mapping across pushes are Exp 3. See `docs/design/range-review.md`.
- `web/`: the viewer app (React, TypeScript, Vite; Playwright and Vitest tests). `prtool serve` serves its build from `web/dist` and a JSON API (`/api/stories`, `/api/story/...`, `POST /api/review/...`). Build with `cd web && npm ci && npm run build`. The app marks hunks, files, groups, categories or everything as reviewed with no reload, with keyboard review; the CSP is `script-src 'self'`. Code is syntax-highlighted with Shiki (JavaScript regex engine, no wasm; one lazy chunk per language and theme; colours via CSS custom properties, no inline styles), with line-number gutters and a wrap toggle; the left tree can be hidden (`b`) and resized. With Hide reviewed on, marking keeps the reading position. The tree panel has its own header (Story | Files | Category and hide), and a narrow strip with the view buttons when collapsed. Group editing is CLI and agent only (`prtool story edit`, `prompts/story-editor.md`); the viewer has no editing UI and the server has no edit endpoints.
- `prtool serve [--port n] [--root dir]`: the viewer over HTTP on 127.0.0.1 only: a per-run login token (cookie), Host/Origin/fetch-metadata checks, and a CSP. Nothing leaves the machine. Review progress is local under `reviews/`; edits write new story files under `stories/`.
- `prtool story render --story <file> --snapshot <dir>`: one self-contained HTML page of a valid story over the diff, with a story view and a files view. No script; local file only.
- `prtool story path <owner/repo#n>`: creates and prints the owner-only `stories/` folder for the agent's `PrStory`.
- Schema 1.1: `producer.redactionPolicyVersion` is optional for `retroAuthor`.

## Next, in order

1. Exp 1 is recorded as passed (`docs/experiments/README.md`).
2. Exp 2, change classification (plan: `docs/experiments/exp2-classification.md`).
3. Shared story store (an Issue per PR) so a team reviews the same structure.

## Open questions

1. Viewer tech: React over an ASP.NET Core API, or Blazor?
2. Where does a real authoring agent's `PrStory` live: on the PR branch, a PR comment or artefact, or a sidecar?
3. Is posting tours back to GitHub as review comments in scope, or viewer-only?
4. Who can be reviewers in a small user study?
