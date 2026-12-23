# M0 plan: foundation (Exp 0)

- Owner of this plan: Gandalf. Status: proposed, 2026-12-09. **Latest revision: Bilbo (assigned successor), 2026-12-23**, for Elrond's and Faramir's reviews of the CLI-first docs: new WI-22 and WI-22b (`producer.redactionPolicyVersion` optional for `retroAuthor`), the authoring-session allowlist and bypass probes (WI-20), the story path moved to `stories/` (outside the denied globs), and the conditions before real-PR runs (WI-21). Earlier revisions are in the decisions log (`.squad/decisions.md`).
- Sources of truth:
  - Goals: `docs/PLAN.md` §4 and §10.
  - Architecture: `docs/adr/ADR-0001-solution-layout-and-stack.md` and `docs/adr/ADR-0002-cli-first-no-llm-client.md` (CLI-first; the leak rule).
  - Contract: `docs/schema/` (the README invariants are normative).
  - Security: `docs/security/threat-model.md` (Faramir). `docs/security/redaction-spec.md` is deferred (merged code stays, dormant).
- Gate: PLAN §4.5 exit criteria (mapping in section 4).
- Not regulatory guidance. These outputs are review aids only (PLAN §8, threat model §1 FCA note).

## 1. Ground rules for every work item

- One branch per work item (`m0/wi-NN-<slug>`), a small PR, and **one reviewer pass** by Elrond (WI-16) before merge. Faramir adds one sign-off pass only where an item says so. There are no multi-round review requirements. Mutation tables and extra review rounds apply only to the validator (WI-04, WI-10, WI-11). Trunk-based: rebase on `main` and merge quickly.
- Each item has exactly **one owner**. Reviewers are listed separately and do not co-own.
- CI never touches `gh`, a git remote of the benchmark repo, `fixtures/raw/` or `.prtool/`. Tests that need them are `LocalOnly` and skip when their prerequisites are missing. No model is called anywhere in prtool.
- Committed test data lives only in `fixtures/synthetic/`. Any secret-shaped test value is built at runtime, never written as a literal.
- Never commit anything from `fixtures/raw/` or `.prtool/`, or anything derived from a real snapshot, without a recorded user decision. Never log tokens or keys. Never shell out through a shell; use `ProcessStartInfo.ArgumentList`.
- Items that touch fixtures, the git fallback or the authoring-session deny rules (WI-06, WI-07, WI-20) also get Faramir's sign-off (WI-15), as the same single pass. The threat model's per-PR checklist applies to every PR.
- `main` has an initial commit (approved by the user, 2026-12-09), so branches can be cut. Agents may commit on their own work-item branch (user directive, 2026-12-09). Merging to `main` waits for Elrond's gate (WI-16), and nothing is pushed without an explicit user instruction (coordinator working rules).
- **Public repository** (user decision 2026-12-10): tracked files never name the benchmark repository, its PRs (numbers or titles), internal hostnames or internal people or teams. Those live only in the gitignored `docs/private/` (`docs/private/benchmark.md`). The repository allowlist comes only from the gitignored `prtool.local.json` (WI-05); the code ships no default.
- Never print, log or copy any token. Agents never read `.env` or `.env.*` files (the user has applied deny-read rules; threat model T-AG-1). prtool reads no model credentials.
- **Retro rules RA-1 to RA-6** (M0 build round 1 retrospective, 2026-12-11; standing for every PR and every brief; Elrond and Faramir enforce them at review). They live here and in `.squad/decisions`, not in GitHub issues (user decision 2026-12-11). **CLI-first amendment (Gandalf, 2026-12-23):** RA-1 and RA-2 (mutation tables, one row per domain member) and any extra review rounds apply only to the validator and its test data (WI-04, WI-10, WI-11). Every other item gets one reviewer pass. RA-3 to RA-6 apply where an item has the input they name; RA-5 (owner and Depends-on) applies to every item, including WI-18 to WI-21 below.
  - **RA-1 Mutation table is an author deliverable.** The PR description lists every rule the PR claims (each spec clause, decision item, acceptance bullet and "Also" bullet). Each row gives the mutant (delete, invert, widen or narrow) and the test that kills it. A mutant that fails to build is invalid, never a kill. Equivalent mutants are named and justified. Reviewers re-run a sample of rows.
  - **RA-2 Rule-isolating inputs over the full rule domain.** Each row's killing input is caught only by the rule under test (no masking by a broader rule). A rule over an enumerated domain (list members, base/head, given/resolved path, nesting depth, added/removed/context) gets one row per member.
  - **RA-3 Parse what you check, fail closed.** Every parser or classifier of untrusted or security-relevant input has an explicit Unknown outcome treated as the most restrictive result, recognises input by full structural shape (never by prefix), and accounts for every row or line (otherwise an error). Each such parser has a test with an unrecognised input that must be refused, excluded or scanned.
  - **RA-4 Verify in the consumer's engine.** The PR names the consumer of each check and verifies it in that engine: schema regex in ECMA (ajv 8, `u` and non-`u`); a .NET or Python port of a schema regex anchors with `\z` and re-runs the same vectors; JSON Schema lengths count code points; path security decisions use the canonical path from the opened handle, not the spelled path. Cross-engine vectors are committed as test data.
  - **RA-5 Owner and dependency check for every "implemented in / owned by WI-x" claim.** Before hand-back the author confirms that WI-x's Depends on lists every input the rule needs, that WI-x's deliverable or acceptance text names the rule, and that WI-x has exactly one owner. If any check fails, the author routes a plan amendment to Gandalf in the same PR.
  - **RA-6 The independent oracle differs from the author.** Where a spec has a numbered test suite (redaction-spec §8, the validator corpus), someone other than the implementer writes the cases.

## 2. Dependency graph and parallel lanes

```
                           WI-01 scaffold + CI (Gimli)  [delivered]
   +-----------+-----------+-------------+-------------+-----------+
   |           |           |             |             |           |
 Lane A      Lane F      Lane B        Lane D        Lane C      Lane E
 (Gimli)     (Legolas)   (Gimli)       (Samwise)     (Galadriel) (Faramir)
 WI-02       WI-03       WI-05         WI-10         WI-R1       WI-14
  diff,       types,      gh wrapper    validator     (delivered, (delivered)
  HunkRef     URIs,       + config      cases         dormant)    WI-15
              IntervalSet WI-06 store                              sign-offs
                 |         |            WI-11 property
              WI-04a core  |            WI-12 golden
              WI-04        |             (needs 07, 04b)
               validator   |
              WI-04b       v
               baseline  WI-07 fetch + snapshot
                 |         |
                 |    WI-18 `prtool hunks --json`   (Gimli, Lane A; needs 02, 06, 07)
                 |         |
                 |         |
              WI-22 schema MINOR: redactionPolicyVersion optional for retroAuthor
               (Gandalf; needs 04; WI-22b validator update, Legolas; WI-10 (f) cases, Samwise)
                 |         |
                 +----> WI-19 `prtool coverage`     (Gimli, Lane A; needs 04, 18, 22)
                           |
                  WI-20 retro-author instruction file (Galadriel; needs 04, 18, 19, 22)
                           |
                  WI-21 Exp 1 on one benchmark PR (Galadriel + user; needs 04, 07, 18, 19, 20, 22)

   WI-16 review gate (Elrond, one pass per item) | WI-17 exit check (Gandalf)
```

| Lane | Owner | Items | Notes |
|---|---|---|---|
| A | Gimli | WI-02 (delivered), WI-18, WI-19 | WI-18 and WI-19 are new. WI-19 needs WI-04 and WI-22 from Lanes F and G. |
| F | Legolas | WI-03, WI-04a, WI-04, WI-04b, WI-22b | Moved from Gimli by user decisions (2026-12-09, 2026-12-11). WI-04 (f) needs WI-06 merged. WI-22b is the validator side of WI-22. |
| G | Gandalf | WI-22 | Schema text for `producer.redactionPolicyVersion`. Needs WI-04. Blocks WI-19 (e), WI-20 and WI-21. |
| B | Gimli | WI-05, WI-06, WI-07 | WI-07 is re-scoped (fetch and snapshot only; the secret scan and WI-07s-a moved out with redaction). Critical path to WI-18. |
| C | Galadriel | WI-20, WI-21 (WI-R1 delivered) | WI-20 and WI-21 are new and need WI-22. WI-R2, WI-R2b, WI-08 and WI-09 are retired or deferred. |
| D | Samwise | WI-10, WI-11, WI-12 | WI-10 starts on day 1; its clause (f) (the WI-22 cases) waits for WI-22. WI-R3 is deferred (WI-R3a merged). |
| E | Faramir | WI-14 (delivered), WI-15 | WI-15 is one pass per item named in it. |
| Gates | Elrond, Gandalf | WI-16, WI-17 | |

**Critical path** (to the exit check): WI-01 -> WI-06 -> WI-07 -> WI-18 -> WI-19 -> WI-20 -> WI-21 -> WI-17. WI-04 (Legolas) must land before WI-19. A second chain, WI-04 -> WI-22 -> WI-22b, must land before WI-19 (e) and WI-20; it runs in parallel with WI-06 to WI-18, and joins the critical path if it is not done by the time WI-18 merges. Gimli carries WI-06, WI-07, WI-18 and WI-19 in sequence, so those are the schedule risk (section 5).


There is no WI-13. The number is unused; the other items keep their numbers so that references from the threat model, the redaction spec and `.squad/decisions` stay valid. WI-18 to WI-22 (and WI-22b) are new (CLI-first).

## 3. Work items

### Retired and deferred items (CLI-first, ADR-0002)

The earlier text of these items is in git history (the `main` commit before `m0/plan-cli-first`). Code already merged for them stays unless noted.

| Item | Status | One line |
|---|---|---|
| WI-07s-a | deferred (redaction) | Redaction key provider, canonical `.prtool` check, denylist loader, `Redactor` factory. Not started. |
| WI-07s | deferred (redaction) | Fetch-time secret and PII scan, exit code 10, file-backed key provider. May return as a filter in `prtool fetch`. Not started. |
| WI-R2 | deferred (redaction) | Redaction detectors §3.3 to §3.6. Whatever merged stays dormant; the rest is not started. |
| WI-R2b | deferred (redaction) | PEM context rule and base64 body-run heuristic. Not started. |
| WI-R3 | deferred (redaction) | Redaction test suite. WI-R3a (traceability table and gap tests) merged and stays; the rest is not started. |
| WI-08 | retired (LLM client) | LLM provider, gateway client, `llm ping`, `.env.example`. PRs closed unmerged. |
| WI-09 | retired (LLM client) | Response cache, cost budget, egress audit, response redaction, debug capture. Not started. |
| WI-R1 | delivered, dormant | Redaction engine and types merged; not used by any command until redaction returns. |

Items that stay with reduced scope: WI-06 (no security-findings file), WI-07 (fetch and snapshot only), WI-15 (one pass per item).


### WI-01: Solution scaffold and CI (Gimli)
- **Deliverables:**
  - `global.json` (exact 10.0.x SDK, `latestPatch`).
  - `Directory.Build.props` and `Directory.Packages.props` per ADR-0001 §5.
  - `nuget.config` (`<clear/>`, nuget.org only, package source mapping).
  - `.editorconfig`.
  - The solution with the M0 projects from ADR-0001 §2 (Core, Redaction, GitHub, Store, Store.Evaluation, Cli, plus their test projects and Architecture.Tests), each holding only a placeholder. (Amended by ADR-0002: no `Llm` project; Gimli removes the one already scaffolded.)
  - `packages.lock.json` for every project.
  - `.github/workflows/ci.yml` per ADR-0001 §8: actions pinned by SHA, `permissions: contents: read`, no secrets, and the gitleaks step (pinned, checksum-verified CLI, `gitleaks git --redact`). The checkout step uses `fetch-depth: 0`, so gitleaks scans the full history rather than one commit.
  - A **fixtures path check** in CI (T-PII-1): the build fails if any tracked file under `fixtures/` (`git ls-files fixtures/`) is outside `fixtures/synthetic/` and is not `fixtures/README.md`. It reads the git index only, never the working tree. (A pre-commit hook for the same check is deferred; see section 8.)
  - `.gitleaks.toml` (default rules) and a documented local script that runs the same pinned gitleaks version (`--staged` as an optional pre-commit hook, full history before a push). It scans git content only, never the working tree, so it never reads `fixtures/raw/` or `.prtool/`. The one exception is `snapshot` mode (WI-07), which scans the author-visible partition only.
  - `.github/CODEOWNERS` (T-SC-1) covering every dependency, build-supply-chain and repository-safety file: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `nuget.config`, `**/packages.lock.json`, `.github/workflows/**`, `.gitleaks.toml`, `.gitignore`, `.gitattributes`, and `.github/CODEOWNERS` itself. **Owners are pending from the user:** every pattern uses the literal placeholder `@OWNER-PENDING-USER-TO-NAME` until the user names the GitHub account or team; whoever receives the names replaces the placeholder (tracked in section 8). Enforcement ("require review from code owners" in branch protection) is switched on when the GitHub remote is created.
  - `fixtures/synthetic/README.md`.
  - `.gitattributes` already marks `*.diff` and `*.patch` as `-text` (added 2026-12-09), so diff fixtures are stored byte-for-byte.
  - `prtool --version` with an OpenTelemetry skeleton (no exporter by default).
- **Depends on:** ADR-0001 accepted, and the user's answer to Q1 (TFM) or acceptance of the default. Q2 is closed (GitHub, GitHub Actions).
- **Acceptance:**
  - (a) CI is green.
  - (b) `dotnet restore --locked-mode` succeeds from a clean checkout.
  - (c) A deliberately misformatted file makes `dotnet format --verify-no-changes` fail. Show this once in the PR, then revert it.
  - (d) `PrTooling.Architecture.Tests` encodes every ADR-0001 §4 rule and passes. Rules for projects that do not exist yet skip until the project exists. They include:
    - `Web.Api` must not reference `Store.Evaluation` unless an evaluation endpoint is agreed;
    - `Store` must not reference `Store.Evaluation` or `GitHub`; `GitHub` must not reference `Store.Evaluation`;
    - `Scoring` (deterministic, M1) is referenced by nothing except `Cli`;
    - the leak-guard rules are checked over transitive solution references.
    `Redaction` grants `InternalsVisibleTo` only to `PrTooling.Redaction.Tests` and references only the BCL (dormant; kept). The rules about `Llm`, `Authoring` and `Scoring.Judge` are removed with those projects (ADR-0002).
  - (e) No package versions appear in any `.csproj`.
  - (f) gitleaks runs in CI and through the local script, and reports nothing on the repository.
  - (g) A check (script or test) confirms that every file listed in the CODEOWNERS deliverable above matches a `.github/CODEOWNERS` pattern.
  - (h) A test runs the fixtures path check against a temporary git repository (never this one, so nothing under `fixtures/raw/` ever enters this repository's history): it fails when an empty `fixtures/raw/x.json` or `fixtures/other/x.txt` is force-added, and passes with only `fixtures/synthetic/**` and `fixtures/README.md` tracked.
  - (i) Faramir signs off (WI-15: gitleaks choice and configuration, CODEOWNERS coverage, fixtures path check).

### WI-02: Diff parser, hunk model, HunkRef, fingerprint (Gimli, Lane A)
- **Deliverables:**
  - A unified-diff parser in `PrTooling.Core` that produces file entries, hunks, line units and file units exactly as defined in `docs/schema/README.md` §3.
  - `h1-` and `f1-` refs and the `dfp1-` fingerprint per §4. None of them hashes line content.
  - Synthetic fixtures in `fixtures/synthetic/diff/` covering:
    - add, delete, and rename with and without edits;
    - 100% rename, copy, binary and mode-only changes;
    - `\ No newline at end of file`;
    - CRLF content;
    - quoted paths with spaces and non-ASCII characters;
    - an omitted `,count` and `@@ -0,0`.
- **Depends on:** WI-01.
- **Acceptance:**
  - (a) It reproduces the four reference refs and the fingerprint in README §4 from `docs/schema/examples/prstory.example.diff`.
  - (b) The number of line units equals the number of `+`/`-` lines on every fixture.
  - (c) A malformed diff produces an INV-DIFF-2 error, not an exception.
  - (d) The architecture test confirms Core does no I/O.

### WI-03: PrStory/ReviewState types, serialisation, anchors, URIs, IntervalSet (Legolas, Lane F)
- **Deliverables:**
  - C# records mirroring both schemas, including `producer.redactionPolicyVersion`.
  - A System.Text.Json source-generated context: camelCase, string enums using the schema values, nulls omitted, `JsonUnmappedMemberHandling.Disallow`.
  - A canonical writer: 2-space indent, LF line endings, UTF-8 without BOM, properties in schema order.
  - A parser and formatter for `pr://`, `comment://` and `group://` per README §7.1–7.2.
  - The link extractor per §7.3.
  - `IntervalSet` per §8.
- **Owner change:** moved from Gimli to Legolas by user decision (2026-12-09) to relieve Gimli's lanes. Gimli reviews, because WI-04 builds on these types.
- **Depends on:** WI-01. It can run in parallel with WI-02.
- **Acceptance:**
  - (a) The `docs/schema/examples/*.json` files round-trip to their canonical form (Samwise checks this in WI-11).
  - (b) INV-VER-1 is implemented.
  - (c) Unknown properties are rejected.

### WI-04: Story validator and `prtool validate` (Legolas, Lane F)
- **Owner change:** moved from Gimli to Legolas by user decision (2026-12-11), so that Gimli's Lane B stays the only Gimli lane. Gimli reviews, because WI-04 builds on Core.
- **Delivery in PRs:**
  - **WI-04a (first PR):** follow-ups (i) to (iii) below and acceptance (e), except that the validator half of (e) (the validator itself reporting INV-SCHEMA for the two-`schemaVersion` root) lands with the second PR; the WI-03 reader half is in WI-04a, through one shared stage-1 function. It also removes the public `DiffParser.MaxPathLength` together with `Core.Diff.DiffSide` (the parser uses `RepoPath.IsValid` and `RepoPath.MaxLength`). WI-04a is the only wave-2 change to Core's public surface; it merges first, and WI-11 P1-P5 and anything referencing `Core.Diff.DiffSide` start after it.
  - **WI-04 (second PR):** the rest of the deliverables, acceptance (a) to (d) and the validator half of (e).
- **Deliverables:**
  - `IStoryValidator` and `IReviewStateValidator` as specified in README §9.
  - Every `INV-*` rule.
  - INV-DIFF-3: when validating against a snapshot, the story's `prRef` (owner, repo, number, `baseSha`, `headSha`) must equal the snapshot manifest's `prRef`. Content-blind refs and fingerprints do not tie a story to content; the SHAs do.
  - `prtool validate --story <file> --snapshot <dir>`. Exit codes: 0 valid; 1 violations, printed as `code pointer message` with no file content; 2 usage or IO error.
  - **Follow-ups carried from the schema rulings and the WI-02/WI-03 reviews (Gandalf 2026-12-10):**
    - (i) Path rule: schema `$defs/path` rejects a trailing '/' (README §2). `RepoPath.IsValid("a/")` becomes false, and `RepoPathTests.Trailing_slash_is_accepted_as_the_schema_pattern_allows` flips to assert rejection. PrLink's own trailing-'/' checks then become redundant; they may stay.
    - (ii) Duplicate members (README §1, §9.2): the validator detects duplicate member names in any object in its own JSON load, before the schema check, and reports INV-SCHEMA; stage 1 is silent when the root has two or more `schemaVersion` members, whatever their values. The WI-03 reader's version pre-scan, which currently reads the first top-level `schemaVersion`, shares WI-04's stage-1 function or counts `schemaVersion` members and stays silent at two or more, so it never reports INV-VER-1 for an ambiguous document.
    - (iii) One model per schema rule in Core: collapse `Core.Diff.DiffSide` onto `Core.Model.Side` (schema `$defs/side`), and the WI-02 parser's path check onto `RepoPath.IsValid`. `PrTooling.Redaction` keeps its own `DiffSide`, because it is BCL-only and references no other project (ADR-0001 §4); the fetch-time filter would map between the two explicitly if redaction returns.
  - **INV-SCHEMA engine (design review 2026-12-11):** Core is BCL-only, so the validator uses a closed-keyword JSON Schema 2020-12 evaluator in Core for exactly the keywords the v1 schemas use; any other keyword in a loaded schema is a load-time failure. Lengths count code points, and patterns use ECMA semantics (`\z` end anchor, `.` excludes U+2028/U+2029), or the evaluator refuses a pattern it cannot translate (RA-4). No schema library is added.
  - `prtool validate --snapshot` reads through WI-06's `IAuthorVisibleSnapshotReader`; the validator API takes story bytes, diff bytes, an optional `PrRef` and a file lookup, and never references `Store`. Only `Cli` wires the reader to the validator.
- **Depends on:** WI-02, WI-03 and (for the second PR) WI-04a. The `--snapshot` wiring needs the WI-06 reader interface (a fake until WI-06 merges). Acceptance (f) needs WI-06 merged; if the second PR is ready first, it merges with the fake and Legolas adds (f) in a follow-up WI-04 PR. Test cases come from WI-10.
- **Acceptance:**
  - (a) Every WI-10 case passes.
  - (b) The example story plus the example diff produces zero violations.
  - (c) Violation order is deterministic.
  - (d) The validator uses the committed schema files, embedded as resources.
  - (e) Follow-ups (i) to (iii) are in place: the flipped `RepoPathTests` case passes, a root with `schemaVersion` "2.0" then "1.0" reports INV-SCHEMA and not INV-VER-1 from both the validator and the WI-03 reader, and Core has one public enum for `$defs/side`.
  - (f) End-to-end `prtool validate --story <file> --snapshot <dir>` test (owned here, not by WI-06; Elrond, wave-2 advisory A4): a synthetic snapshot written by the WI-06 writer in a temporary directory, read through the real `IAuthorVisibleSnapshotReader`, gives exit 0 for a matching synthetic story, exit 1 with INV-DIFF-3 for a story whose `headSha` differs, and exit 2 for a missing snapshot directory.
  - (g) Malformed input (README §9.2 "Well-formed input", Gandalf ruling 2026-12-11), for PrStory and ReviewState alike. The shared stage-1/load path (the stage-1 function from follow-up (ii), used by both the validator and the WI-03 reader) removes one leading BOM with the same BOM removal the WI-03 reader uses (`PrToolJson.StripBom`, private today; WI-04 makes it shared within Core), then checks the whole remaining span with `System.Text.Unicode.Utf8.IsValid` before it scans, so invalid UTF-8 inside a string or member name makes the input malformed and stage 1 silent. Nesting deeper than 64 (root = level 1) is malformed, matching the reader's and `JsonDocument`'s default `MaxDepth`. The validator's own JSON load (the duplicate-member check) also removes the BOM that way first, because `JsonDocument.Parse(bytes)` rejects a leading BOM. Every load failure (`JsonException`, `InvalidOperationException`, or failed UTF-8 validation) becomes one INV-SCHEMA violation at pointer `""` with the parser position in `message`; no exception escapes, and stages 3 and 4 do not run. Unit tests, each for both PrStory and ReviewState: truncated `{"schemaVersion":"2.0",` reports INV-SCHEMA and not INV-VER-1; trailing junk after the object; two root values; a comment; a trailing comma; empty input; invalid UTF-8 with `schemaVersion` "2.0" (byte `FF` in a string value, `FF` in a member name, overlong `C0 AF`, surrogate `ED A0 80`) reports INV-SCHEMA and not INV-VER-1; 65-deep nesting with `schemaVersion` "2.0" reports INV-SCHEMA and 64-deep reports INV-VER-1; a single leading BOM is accepted.
  - (h) WI-04 contract points (README §9.2 stage 2 "Typed values", INV-KIND-1, §9.3; Gandalf rulings 88dc199e, Elrond RC-1 and RC-2 2026-12-11). Code changes, each with unit tests:
    - (h1) A typed-value failure reports INV-SCHEMA at the value's RFC 6901 pointer, never `""`. This includes the catch-all for failures that are not `JsonException`, which gives `""` today.
    - (h2) The strict integer and date-time rules, with the date-time bounds (1 to 7 fraction digits, offset at most 14:00 either way, year 0001 to 9999, UTC instant from `0001-01-01T00:00:00Z` to `9999-12-31T23:59:59.9999999Z`). Negative rows: `7.0`, `7e0`, `2147483648`; date only, no offset, no seconds, `24:00:00`, lowercase `t`, lowercase `z`, an 8-digit fraction, `00:00:00.Z` (empty fraction, which `DateTimeOffset` accepts), `+14:01`, year `0000`, `0001-01-01T00:00:00+01:00`, `9999-12-31T23:59:59-01:00`. Positive rows: `2147483647`, a 7-digit fraction, `+14:00`, `-14:00`, `0001-01-01T00:00:00Z`, `9999-12-31T23:59:59.9999999Z`.
    - (h3) INV-KIND-1 decides "added" and "deleted" by `oldPath` or `newPath` being `/dev/null`, not by `DiffFileStatus`: the file unit of a binary added file satisfies `kind: add`, and `kind: delete` on it reports INV-KIND-1.
    - (h4) A reference to a duplicated id counts as resolved and is not followed at the INV-GRP-3, INV-GRP-4, INV-GRP-5 and INV-LNK-3 sites (no first-other lookup): a `parentId` cycle through a duplicated id reports INV-ID-1 only, and so does a reply cycle through a duplicated `inReplyToId`.

### WI-04b: `prtool story baseline` (Legolas, Lane F)
- **Purpose:** satisfies PLAN §4.5 "every diff line maps to a Change" before any producer exists.
- **Deliverables:** `prtool story baseline <snapshot-dir>` writes `<stories root>/<owner>/<repo>/<n>/baseline.json` (the stories root is `<canonical solution root>/stories/`, resolved like `rawRoot` in WI-07; gitignored; deliberately outside `.prtool/`, which the authoring session may not read, ADR-0002). The story has:
  - `producer.kind = tool`;
  - one change per hunk or file unit (no selection, no class, kind derived from the units);
  - all changes in `ungroupedChangeIds`;
  - no comments and no tours.
- **Follow-up code change (Legolas, with this item):** the writer's current output location moves from `.prtool/stories/` to `stories/`; `.gitignore` gains `stories/`; `prtool purge` (WI-06) also deletes `stories/` (Gimli); the directory is created 0700 like `.prtool/`. This is the only story location (ADR-0002); validate, coverage and the session settings use it.
- **Depends on:** WI-04.
- **Acceptance:** the baseline story is valid for every fetched snapshot (WI-17). Property P6 is covered in WI-11.

### WI-05: Read-only gh wrapper and gh startup check (Gimli, Lane B)
- **Deliverables:**
  - An `IProcessRunner` and a real implementation: argument list, no shell, timeout, cancellation, bounded output, and the environment `GH_PROMPT_DISABLED=1`, `NO_COLOR=1`, `GH_PAGER=`.
  - **Read-only by construction** (T-CR-3):
    - a subcommand allowlist (`auth status`, `pr view`, `pr diff`, `api`, with `api` limited to GET);
    - reject `-X`/`--method` values other than GET, `-f`/`-F`/`--input`, and `graphql`;
    - a repository allowlist read from `allowedRepositories` in `prtool.local.json` (below). There is no default in code.
  - **Local configuration loader** (user decision 2026-12-10; ADR-0001 §2.1), used by WI-05 and WI-07:
    - It lives in `PrTooling.Cli` (the composition root), which passes the values to `PrTooling.GitHub` as options; the library reads no files.
    - **Location rule (ADR-0001 §2.1; threat model T-CR-8):** `--config <path>` if given; otherwise `prtool.local.json` in the prtool solution root, the nearest directory at or above `AppContext.BaseDirectory` that contains `PrTooling.slnx`; otherwise fail closed and ask for `--config`. The loader never uses the current directory or `git rev-parse`, and no environment variable names the file. That file is gitignored. The committed `prtool.example.json` is the template, with placeholder values only.
    - **File checks:** refuse a resolved path with a `fixtures` or `.prtool` directory in it, a symbolic link, or (on Unix) a group- or other-writable file.
    - **Test seam:** the loader takes the start directory for the solution-root search and the optional `--config` value as inputs, and has no current-directory input. Production passes `AppContext.BaseDirectory`; tests pass a temporary directory holding a stub `PrTooling.slnx`.
    - Keys (closed set; an unknown key is an error): `allowedRepositories` (array of `owner/repo`; the gh wrapper and the WI-07 git fallback) only.
    - **Visibility:** every command that uses the allowlist prints one stderr line before its first gh or git call: the config file path, its SHA-256 and the allowlisted repositories.
    - **No defaults in code.** No environment variable can set or extend the list.
    - **Fail closed:** a missing or unreadable file, a file refused by the location rule or file checks, malformed JSON, an unknown key, a missing or empty list, an entry that is not a valid `owner/repo`, or a value left as the template placeholder (`your-org/your-repo`) stops the command before any gh or git call. It prints one actionable line that names the file and the key and points to `prtool.example.json`, and exits with code 2.
  - Input validation for `owner/repo#n` using the schema's `prRef` patterns.
  - A startup check (`gh --version`, then `gh auth status`) that prints one actionable line and no stack trace.
  - Our process never reads or holds the gh token, and never puts it on argv (T-CR-1, T-CR-2).
- **Depends on:** WI-01.
- **Acceptance:**
  - (a) Fake-runner tests cover: gh not installed, not authenticated, timeout, non-zero exit, pagination, and each forbidden verb or flag.
  - (b) Token-shaped strings in gh stderr never reach logs or exception messages (a small local scrub, no dependency on the dormant redaction engine).
  - (c) The `gh.invoke` span carries the subcommand, exit code and duration, and no content.
  - (d) Faramir signs off.
  - (e) Configuration tests, using synthetic values only (`example-org/example-repo`; never the template placeholder as a valid value) in a temporary directory:
    - a missing file, malformed JSON, an unknown key, a missing or empty `allowedRepositories`, an invalid `owner/repo` entry, the template placeholder `your-org/your-repo` and a repository not on the list each fail closed with one actionable line and exit code 2, and no gh or git process is started;
    - a positive path: a file with `example-org/example-repo` loads, and the stderr line shows the path, the SHA-256 and the values;
    - **planted file (T-CR-8):** a fake benchmark checkout (a temporary directory with its own `.git` and a `prtool.local.json` listing other values) is never loaded. With a valid solution-root file the solution-root values win; with no solution-root file and no `--config` the command fails closed (exit 2). A test in a non-parallel collection also sets the process current directory to the fake checkout and gets the same results;
    - no `PrTooling.slnx` above the start directory and no `--config` fails closed (exit 2) and names `--config`;
    - `--config` pointing at a file under a `fixtures/` or `.prtool/` directory, at a symbolic link, or (Unix only, skipped on Windows) at a 0666 or 0620 file fails closed (exit 2).

### WI-06: Snapshot store, manifest, partitions (Gimli, Lane B)
- **On-disk layout** (`fixtures/raw/<owner>/<repo>/<n>/`, directories 0700, files 0600, T-PII-4):
  - `manifest.json`, containing:
    - `snapshotFormatVersion`;
    - `prRef`, where `baseSha` is the merge base;
    - `diffSha256`: SHA-256 over the **stored** `author-visible/diff.patch` bytes, i.e. after the excluded-file replacement below, so it always verifies against what is on disk. It is local only and never copied into stories (stories carry the content-blind `diffFingerprint`).
    - `fetchedAt` and `toolVersion`;
    - `diffSource`: `{ method: "gh-pr-diff" | "git", reason? }`. `git` means the read-only local git fallback in WI-07 produced the diff, and `reason` records why (for example `truncated` or `refused`); the git recipe (options and version) is recorded with it;
    - (no `redactionPolicyVersion`: no fetch-time scan in M0; it returns if redaction does);
    - `emailsDropped: true`;
    - `firstReviewAt` and `bodyEditedAfterReview` (T-EV-2). `bodyEditedAfterReview` is nullable: `null` means unknown, and every consumer treats unknown as edited. Fetch is GET-only (T-CR-3), and the REST pull object has no body-edit time, so fetch writes `null` in M0 (WI-14 open item F-1, Faramir's option 1). Option 2, one fixed read-only GraphQL query, would need a T-CR-3 change and is out of M0 scope;
    - `files[]`, each with `{ path, partition: "author-visible" | "eval-only", sha256 }`;
    - `excludedFiles[]`, each with `{ path, side, reason }`.
  - `author-visible/`:
    - `pr.json`: title, and body with the Bugbot block stripped. The raw body is not stored here.
    - `diff.patch`: raw bytes, except that excluded text files get a **line-preserving** replacement: every hunk body line keeps its prefix character (`' '`, `'+'`, `'-'`), and its content becomes `[[EXCLUDED_FILE:<n>]]`. The `diff --git`, `index`, `---` and `+++` lines and the `@@` ranges stay unchanged. The text after the closing `@@` (git's function-context line) is replaced with the same `[[EXCLUDED_FILE:<n>]]` placeholder, because in a `.key` or `.pem` file git fills it from the private key. HunkRefs and the fingerprint do not use that text, so they are unaffected. `<n>` is the 1-based index in the manifest's `excludedFiles` (no redaction key is needed; amended from redaction-spec §3.8, which is deferred). Binary files are already hunk-less in the diff.
    - `commits.json`: pre-review commits only; sha, message and timestamps; logins but **no emails**.
    - `files/base/**` and `files/head/**`: touched files only, excluded files omitted.
  - `eval-only/`:
    - `pr-raw.json`, `reviews.json`, `review-comments.json`, `issue-comments.json`;
    - `post-review-commits.json`.
- **Post-review partition rule (decided, Gandalf 2026-12-09, adopting Faramir's T-EV-2 proposal):**
  - Let `T` = the earliest of every review's `submittedAt` (any state, any author, bots included) and every inline review comment's `createdAt`.
  - A commit is **eval-only** if its author date **or** its committer date is at or after `T`, compared as UTC instants. Using either date errs towards excluding: rebased pre-review commits may be excluded, which is the safe direction. "At or after" (`>=`) makes ties eval-only; it amends the earlier "after" wording (Faramir's suggestion, recorded in `.squad/decisions`).
  - Pending reviews with a null `submittedAt` do not count towards `T`; dismissed reviews do.
  - If the PR has no reviews and no inline comments, every commit is author-visible.
  - The fixup diffs stay in the final diff. That cannot be avoided, and every write-up must say so (T-EV-3).
- **Types:**
  - `AuthorVisibleSnapshot` and `IAuthorVisibleSnapshotReader` live in `PrTooling.Store`. The reader is rooted at `author-visible/`. No member returns or reaches eval-only data, raw paths or the snapshot root.
  - `EvaluationSnapshot` and `IEvaluationSnapshotReader` live in `PrTooling.Store.Evaluation`.
  - The writer is used only by `fetch`.
  - Gimli commits the `IAuthorVisibleSnapshotReader` interface first, so WI-04 can wire `prtool validate --snapshot` against a fake. The end-to-end `validate --snapshot` test is WI-04 acceptance (f) (Legolas), not a WI-06 deliverable.
- **Also:**
  - Path safety for every written path: the schema path rules, no symlinks, and the resolved path stays under the root.
  - Bugbot stripping, with delimiters identified from real bodies during WI-07. Fail closed on an unterminated block.
  - `prtool purge` deletes `fixtures/raw/` and `.prtool/` (including the git-fallback repositories under `.prtool/git/`) after confirmation (threat model §1.1 item 7).
  - JSON Schema `docs/schema/snapshot-manifest.v1.schema.json`, authored by Gimli and reviewed by Gandalf.
- **Depends on:** WI-01, and WI-14 for the field allowlist.
- **Acceptance:**
  - (a) Architecture tests show that `Store` does not reference `Store.Evaluation`.
  - (b) The author reader cannot read `../eval-only/x`.
  - (c) Path-traversal fixtures are rejected: `../`, absolute paths, `\`, NUL, symlinks.
  - (d) No email address appears in the author-visible JSON files (`pr.json`, `commits.json`) or in the manifest as a field value: email fields are never written (WI-14 (a) allowlist), and the test checks every written field against the allowlist. Email text inside free text (title, body, commit messages, diff content) is not scanned in M0; this is a recorded residual under the user's assumption (ADR-0002) and returns with redaction.
  - (e) File permissions are tested on macOS and Linux.
  - (f) The post-review rule is tested on synthetic timelines: no reviews; a review between commits; a rebased commit with an old author date and a new committer date; a commit timestamped exactly at `T` (eval-only); timestamps in different UTC offsets that are the same instant.
  - (g) The manifest's `diffSource` is written for both methods and validates against `snapshot-manifest.v1.schema.json`. The manifest writes `bodyEditedAfterReview` as `null` when unknown (always in M0, F-1), and `snapshot-manifest.v1.schema.json` permits `null` for it.
  - (h) Every written snapshot JSON file contains only fields on the WI-14 (a) field allowlist.
  - (i) Faramir signs off.

### WI-07: Fetch and snapshot a PR: `prtool fetch <owner/repo#n>` (Gimli, Lane B)
- **Deliverables:**
  - Run the gh startup check, then fetch:
    - PR metadata;
    - the merge base (`gh api repos/{o}/{r}/compare/{base}...{head}`, field `merge_base_commit`);
    - the diff;
    - the touched files at base and head;
    - commits, reviews, inline comments and issue comments.
  - **Commit completeness (WI-14 open item F-2):** the pull commits endpoint returns at most 250 commits. If the PR's `commits` count from `gh api repos/{o}/{r}/pulls/{n}` exceeds the number of commits fetched, fetch fails closed: one actionable line, a non-zero exit code, and no snapshot written. The post-review partition (WI-06) cannot be computed from a partial commit list.
    - List endpoints are read with plain `gh api --paginate` through the merged WI-05 `GhClient.ApiGetAllPagesAsync`, which already flattens gh's back-to-back page arrays (`][`) into one list (`ConcatenatedArrays`, a `Utf8JsonReader` with `AllowMultipleValues`). `--slurp` is not used: `GhArgumentPolicy` refuses it, and no policy change is needed (Elrond, wave-2 P1, option (a)). Flattening is therefore not a guard against a short list; the count check below is.
    - The check is enforced twice: in fetch, and again in the WI-06 snapshot writer, which holds both the PR `commits` count and the commits array and refuses to write when the count is greater than the array length. The writer check is the independent guard (Faramir, WI-06 advisory A4).
  - **Snapshot root (Faramir, WI-06 advisory A3):** the writer's `rawRoot` is derived from the canonical prtool solution root (WI-05 location rule, step 2), never from the current directory. Fetch canonicalises the solution root and requires the canonical `rawRoot` to equal `<canonical root>/fixtures/raw`, compared ordinal (the same check as `prtool purge`); otherwise it fails closed before writing. A `fixtures/` that is a symbolic link therefore cannot move snapshots outside the repository.
  - **Bugbot markers (Faramir, WI-06 advisory A6):** confirm the Bugbot start and end markers against real PR bodies (the user does the read, or approves it explicitly; threat model T-AG-1), and update the WI-06 stripper if they differ from the provisional ones. Only the marker strings (a third-party product's generic markup) may be committed; the bodies, PR numbers and repository stay in `docs/private/`. A body that carries a Bugbot summary without the confirmed markers is a known gap until this is done.
  - **Apply before writing to disk:**
    - the file exclusions (binary and key-material files, as listed in redaction-spec §3.8; the classifier is in the merged `PrTooling.Redaction` and stays the single list);
    - email removal by the field allowlist (commit author and committer). The one recorded exception is the git fallback's two commit objects inside `.prtool/git/` (below; threat model T-PII-2); nothing from them reaches the snapshot with an email.
  - Partition the data per WI-06.
  - Parse the diff (WI-02) as a self-check.
  - Make the command idempotent: skip when the manifest matches; `--force` refetches.
  - Emit OpenTelemetry spans.
  - **Snapshot scan for condition (d):** a `snapshot <dir>` mode in `eng/gitleaks.sh` (pinned gitleaks, `gitleaks dir --redact`) over the author-visible partition only, never the eval-only partition. The engineer runs it before authoring. It never prints a secret value (file, rule and line only). A finding stops the authoring run. Gimli implements it with this item.
  - **No secret scan in fetch, no exit code 10.** A secret in a PR is a finding for the engineer, and the agent reads only what the engineer may already read (ADR-0002 assumption). The scan returns as a filter here if redaction does.
  - Do not fetch linked work item text (threat model §1.6).
- **Post-review rule notes (Faramir's T-EV-2 residuals, non-blocking):** a commit is eval-only if its author or committer date is at or after `T`, compared as UTC instants (WI-06). Record, without using them in `T`, the count and timestamps of top-level PR (issue) comments relative to commits in the manifest, so we can decide in M1 whether those comments should also move `T`.
- **Truncated diffs: read-only git fallback** (user decision E, 2026-12-09; closes ADR-0001 Q5):
  - **Expected file count:** `changed_files` from `gh api repos/{o}/{r}/pulls/{n}` (a GET on the allowlisted repository). Not `gh pr view --json files`, which may stop at 100 files.
  - Detect truncation: `gh pr diff` fails or refuses for size, or its file count differs from `changed_files`. Expected for the largest benchmark PRs (see `docs/private/benchmark.md`).
  - **Fall back to local git, fetching exactly two commits** (threat model §1.1 item 2, T-CR-7, T-PII-2):
    1. Create an **empty bare repository** at `.prtool/git/<owner>/<repo>/` (gitignored, directories 0700) with `git init --bare` and an empty template directory. Nothing is cloned.
    2. Run `git fetch --depth=1 --filter=blob:none <allowlisted url> <mergeBaseSha> <headSha>`, where `<allowlisted url>` is `https://github.com/<owner>/<repo>.git` for a repository on `allowedRepositories` and `<mergeBaseSha>` is `merge_base_commit.sha` from the gh compare call above (the same value as the manifest's `prRef.baseSha`). No other ref, branch, tag or history is fetched.
    3. Compute the diff from `<mergeBaseSha>` to `<headSha>` locally with a fixed recipe that disables external diff drivers and textconv (`--no-ext-diff --no-textconv --no-color`). Git fetches only the blobs that diff needs, from the same allowlisted URL.
    4. Check that its file count matches `changed_files`.
  - **What the bare repository holds:** the two commit objects (merge base and head), their two root trees and the trees below them, and the blobs the diff needed. The two commit objects carry their author and committer **names and emails** and their messages. They stay inside `.prtool/git/` (0700), are never copied into the snapshot (emails are still dropped from `commits.json`, WI-06), and are deleted by `prtool purge` under the retention rule (threat model §1.1 item 7, T-PII-2).
  - Build-phase check (Gimli, WI-07): if the installed git refuses `--filter` on a URL that is not a configured promisor remote, the wrapper may register the same allowlisted URL as the bare repository's only remote, with the partial-clone settings, during step 1. That configuration is written by prtool from the allowlist, never from user input, and it does not change the fetch argument assertions in (d) below.
  - **Git access is read-only** (threat model T-CR-7): a git wrapper on the WI-05 `IProcessRunner` (argument list, no shell) allows only:
    - `init --bare` at the `.prtool/git/<owner>/<repo>/` path;
    - `fetch --depth=1 --filter=blob:none` against the allowlisted repository's URL with exactly the two SHAs;
    - local read commands (`rev-parse`, `diff`, `cat-file`, `show`) on that repository, naming only the two fetched SHAs (`<sha>`, `<sha>:<path>`, `<sha>^{tree}`), with `diff` only between them (user override 2026-12-09, Elrond R3-1).
    Every git invocation except the fixed-recipe diff sets `GIT_NO_LAZY_FETCH=1`, so no read can lazily fetch a third commit and its emails. It rejects `clone`, `push`, `remote add` and `remote set-url` from input, `config` writes from input, `submodule`, any fetch without `--depth=1`, any refspec other than the two SHAs, and any URL that embeds credentials or is not on the allowlist. Every invocation sets `GIT_TERMINAL_PROMPT=0` and `-c core.hooksPath=<empty directory under .prtool/git/>`, and `init` uses an empty template directory, so no hook can run. It relies on the user's existing git credential setup; our process never reads or passes a token.
  - The git-derived diff goes through the same exclusions and partitioning as a gh diff. The manifest records the method in `diffSource` (WI-06).
- **Depends on:** WI-02, WI-05, WI-06.
- **Acceptance:**
  - (snapshot scan) Plant a canary secret in a synthetic author-visible partition and run `eng/gitleaks.sh snapshot` on it: the canary value and a prefix of it appear in none of stdout, stderr or any report file; a finding gives a non-zero exit; pointing the mode at the raw root or the eval-only directory is refused; it scans only the author-visible partition.
  - (a) The user runs fetch on the 5 benchmark PRs listed in `docs/private/benchmark.md` (the benchmark core; the M0 exit gate, user decision 2026-12-09). Each succeeds, its diff parses, and its file count matches GitHub's. The other candidate PRs listed there are optional for M0. WI-07s is deferred, so this run no longer waits for it. The consequence is recorded, not hidden: emails inside free text (title, body, commit messages) stay in the snapshot (threat model T-PII-2 residual, ADR-0002 condition (c)), so those conditions gate authoring (WI-21), not this run: fetch sends nothing to a provider. The user's run is recorded in the WI-17 exit note (section 4), and no WI-07 PR holds it (Elrond, wave-2 P4).
  - (b) A re-run does nothing.
  - (c) Excluded files are absent and listed in the manifest.
  - (d) Fake-runner tests:
    - a truncated or refused `gh pr diff`, or a file count that differs from `changed_files`, triggers the git fallback, and the manifest records `diffSource.method = "git"`;
    - the expected file count comes from `gh api repos/{o}/{r}/pulls/{n}` `changed_files`, not from `gh pr view --json files`;
    - the fallback runs `init --bare` and then exactly one `fetch`, and never `clone`;
    - the `fetch` argument list contains `--depth=1` and `--filter=blob:none`, the allowlisted URL, and **exactly two SHAs: the merge base from the compare call and the head SHA**, with no other refspec;
    - every git invocation carries `-c core.hooksPath=<empty dir>` and `GIT_TERMINAL_PROMPT=0`, and every invocation except the fixed-recipe diff carries `GIT_NO_LAZY_FETCH=1`;
    - a read that names a third SHA (or a `diff` not between the two SHAs) is rejected (R3-1);
    - `clone`, `push`, `remote add`, `remote set-url`, `config` writes, `submodule`, a fetch without `--depth=1`, an extra refspec, a non-allowlisted repository and a URL with embedded credentials are each rejected;
    - no argv built by prtool contains a token;
    - F-2: a PR whose `commits` count exceeds the number of commits fetched (for example 251 reported, 250 returned) fails closed with no snapshot directory written, and a PR whose count equals the number fetched proceeds;
    - F-2 in the writer (RA-2, isolated from the fetch check): the snapshot writer called directly with a `commits` count greater than the commits array length refuses and writes nothing;
    - a two-page list response in gh's plain `--paginate` form (`[...][...]`) is flattened into one list holding every element of both pages, and the argument list carries `--paginate` and not `--slurp`.
  - (d2) Snapshot root (A3): with `fixtures/` replaced by a symbolic link to a directory outside the solution root, fetch fails closed and nothing is written outside the solution root; with the current directory set elsewhere, `rawRoot` is still under the solution root.
  - (d3) Bugbot markers (A6): the confirmed markers are recorded (marker strings only), and WI-06's strip tests run against them.
  - (e) Faramir signs off.

### WI-18: `prtool hunks --json` with stable hunk ids (Gimli, Lane A)
- **Purpose:** the host agent's input. It reads the PR as hunks it can cite by id in a `PrStory`.
- **Deliverables:** `prtool hunks <owner/repo#n> [--file <path>] [--context]` writes JSON to stdout:
  - one entry per file unit and hunk, with the `f1-` or `h1-` ref exactly as the validator expects (README §3, §4), the path, side ranges and the diff lines (kind, line number, text);
  - for excluded files, the placeholder text from WI-06, never the content;
  - `--context` adds the PR title, the body (Bugbot block stripped) and the pre-review commit messages, all from the fetch-time copy in the author-visible partition (never re-fetched; if the body was edited after review, T-EV-2 applies);
  - a deterministic order and byte-stable output (same snapshot, same bytes).
- **Reads only the author-visible partition**, through `IAuthorVisibleSnapshotReader`. It never resolves `IEvaluationSnapshotReader`.
- **Depends on:** WI-02, WI-06, WI-07.
- **Acceptance:**
  - (a) Every ref it prints is accepted by the validator for the same snapshot: a story built only from printed refs has no INV-COV unknown-ref violations (synthetic fixture).
  - (b) Output is byte-identical across two runs, and contains no eval-only content (a canary string planted in a synthetic eval-only partition never appears in stdout, stderr or exit messages, including on error paths such as a missing snapshot or a bad `--file`).
  - (c) Excluded files appear as placeholders only.
  - (d) The command path never resolves `IEvaluationSnapshotReader` (a DI test).
  - (e) End-to-end, in the style of WI-04 (f): a synthetic snapshot written by the WI-06 writer in a temporary directory and read through the real `IAuthorVisibleSnapshotReader` gives exit 0 and the expected JSON; a missing snapshot directory gives exit 2.
  - (f) Elrond's single review pass.

### WI-19: `prtool coverage` (Gimli, Lane A)
- **Purpose:** a readable feedback signal for the agent, next to `prtool validate`.
- **Deliverables:** `prtool coverage --story <file> --snapshot <dir>` prints, per hunk ref and path: covered, uncovered, or covered more than once, with totals and a percentage. It prints refs and paths only, no diff content. Exit codes: 0 full single coverage, 1 not, 2 usage or IO error. It reuses the validator's coverage rules; it does not reimplement them.
- **Depends on:** WI-04 (Legolas; the validator, its stage-1/load path and its coverage rules), WI-18 (ref format), WI-22 (clause (e) uses a `retroAuthor` story with no `redactionPolicyVersion`, which the schema accepts only after WI-22 and WI-22b).
- **Acceptance:**
  - (a) On every WI-10 coverage case, its uncovered and double-covered sets equal the validator's INV-COV findings.
  - (b) The baseline story (WI-04b) gives 100% for every synthetic fixture.
  - (c) Output is deterministic and carries no line content. The eval-only canary never appears in its stdout, stderr or exit messages, including on error paths.
  - (d) The story is loaded through the same shared stage-1/load path as `validate` (WI-04 (g)). A malformed story (truncated, trailing junk, invalid UTF-8, 65-deep nesting) exits 1 with one INV-SCHEMA at pointer `""` and prints no coverage figures; no exception escapes. A story with a duplicated id is judged as WI-04 (h4) does (the duplicate counts as resolved).
  - (e) End-to-end as in WI-04 (f), with a `retroAuthor` story that has no `redactionPolicyVersion` (as WI-20 produces): a snapshot from the WI-06 writer, read through the real reader, gives exit 0 for a fully covering story, exit 1 for a story that leaves a hunk uncovered, and exit 2 for a missing snapshot directory.
  - (f) Elrond's single review pass.

### WI-20: Retro-author instruction file (Galadriel, Lane C)
- **Deliverables:**
  - The protocol of PLAN §7 as one instruction file in two forms: a Claude Code skill (`.claude/skills/prtool-retro-author/SKILL.md`) and Copilot instructions (`.github/instructions/prtool-retro-author.instructions.md`), generated from one source so they cannot drift.
  - It tells the agent to: read `prtool hunks --json --context`; group by intent; classify with the rubric; write a story with at least one tour to `<stories root>/<owner>/<repo>/<n>/story.json` (the absolute path, as printed by prtool; the session's working directory is a clean directory outside the repository and holds no story); run `prtool validate` and `prtool coverage`; fix and repeat for a fixed number of rounds; then stop and report. It names the producer fields to record (model, instruction-file version) and does not set `redactionPolicyVersion` (WI-22).
  - It treats PR text as untrusted data (T-PI-4) and says so in its own text.
  - **The leak rule (ADR-0002):** an example settings file for the authoring session (`docs/security/authoring-session-settings.example.json`, Claude Code) and a short "start an authoring session" note. The example is an allowlist, not only denies:
    - Bash allows only `prtool hunks`, `prtool coverage` and `prtool validate`; `curl`, `wget`, `git`, `gh`, `sh`, `bash`, `zsh` and `env` are also denied;
    - a strict MCP configuration with no servers;
    - a clean working directory outside the repository with no squad context and auto-memory off;
    - `permissions.defaultMode: "dontAsk"`;
    - Read, Grep and Glob **allowed** on the absolute stories root (`<root>/stories/**`), so the session can read its own story (Edit and Write on an existing file need a prior Read); the denies below still win;
    - Edit and Write allowed only under the absolute path of the stories root, with **required** denies for `prtool.local.json`, `.claude/**`, the skill file, `.github/instructions/**` and `.mcp.json`;
    - Read, Grep and Glob denies anchored to absolute paths (`//**/fixtures/raw/**`, `//**/.prtool/**`, `//**/.env`, `//**/.env.*`), none of which matches the story path; no web fetch.
  - **Copilot is not permitted for the authoring session.** The note says so. The Copilot instructions file is still generated, for the engineer's own use, until WI-20 shows an equivalent control (confirm whether Copilot's built-in GitHub tooling can be switched off for a session).
  - The instruction file names no organisation, repository, host or person.
- **Depends on:** WI-04, WI-18, WI-19, WI-22, ADR-0002.
- **Acceptance:**
  - (a) A test (Samwise's helper, run in CI) checks that the example settings file has the Bash allowlist and the listed Bash denies, the strict MCP configuration, `defaultMode` `dontAsk`, the required Edit/Write denies, the Read, Grep and Glob allows on the absolute stories root, the absolute-anchored Read, Grep and Glob denies and the web denies; that the story path matches the stories-root allows and no deny glob; and that the skill and the Copilot file carry the same version marker.
  - (a2) Bypass probes (`LocalOnly`, run in a real authoring session with the example settings; Samwise writes the probe list, the user runs it): a canary file planted in a denied area cannot be read with `cat` or `grep`, or with the Read tool by absolute path (also Grep and Glob); an absolute-path `gh`, `env gh`, `sh -c` and `curl` each fail. The probe results are recorded in the PR.
  - (a3) The eval-only canary (WI-18 (b)) never appears in the stdout, stderr, exit messages or manifest output of `hunks`, `coverage` or `validate`, including on error paths (missing snapshot, malformed story; the malformed-story error never echoes the offending token), and when `validate --story` names the eval-only canary file or `coverage --snapshot` names the raw root or the eval-only directory. Output for those is paths and error class only.
  - (a4) Verification of the anchor syntax (`LocalOnly`, in a real session; no redesign): confirm `//**/...` matches for Read, Grep and Glob, that `dontAsk` behaves as described, and that a symlinked path (macOS `/tmp` to `/private/tmp`) and a `..` path to the canary are also denied. If `//**` does not match, fall back to generating the settings with the engineer's concrete absolute paths. Record the result in the PR.
  - (b) On a synthetic fixture, a hand-run of the skill produces a story that `prtool validate` accepts, including a second round that edits the existing story (recorded in the PR; done in WI-21 on a real PR). The story has no `redactionPolicyVersion`, which is valid only after WI-22 and WI-22b.
  - (c) Faramir's sign-off (WI-15) on the deny rules and the leak rule, and Elrond's single review pass.

### WI-21: Exp 1 on one benchmark PR (Galadriel, with the user)
- **Precondition:** all of ADR-0002's "Conditions before any run on real PRs" (a) to (f) hold, with the confirmation or risk acceptance written down in `docs/private/` and naming the security or compliance contact, or the risk owner. A verbal decision, or a decision with no named owner, does not satisfy it. The user has also created `prtool.local.json` and the benchmark list in `docs/private/`.
- **Deliverables:**
  - The user runs `prtool fetch` on one benchmark PR, runs `eng/gitleaks.sh snapshot` over the author-visible partition (a finding stops the run; ADR-0002 (d)), starts an authoring session with the WI-20 settings, and has the host agent author a story.
  - Galadriel writes `docs/experiments/EXP-01-story-grouping.md` (generic, no private specifics) with the hypothesis, method, and the result: validate rounds, final coverage, model, instruction-file SHA, number of groups, and the user's 1 to 5 coherence rating and preference against the flat view.
  - The leak check: the authoring session transcript contains no review comment or post-review commit text (user check, with the planted-canary test from WI-18 as the automated half).
- **Depends on:** WI-04, WI-07, WI-18, WI-19, WI-20, WI-22.
- **Acceptance:** the story is valid with 100% coverage; the write-up records every field above and the decision (adopt, iterate, drop); the user has seen the grouped view or the story JSON and rated it. A failed run is a valid result and is written up.


### WI-22: Schema MINOR: `producer.redactionPolicyVersion` optional for `retroAuthor` (Gandalf, Lane G)
- **Why:** the schema requires `redactionPolicyVersion` for `kind=retroAuthor`, and its description says it is the policy applied to every input sent to the model. Redaction is deferred, so under CLI-first there is no honest value. WI-20 (b) needs a story that `prtool validate` accepts, and WI-20 records only the model and the instruction-file version. Stamping a made-up version would be a false claim, and `"none"` fails the semver pattern.
- **Deliverables (Gandalf):** in `docs/schema/prstory.v1.schema.json`, `docs/schema/README.md` and `docs/schema/examples/`:
  - remove `redactionPolicyVersion` from the `retroAuthor` `required` list (a loosening, so a MINOR under README §1); keep the semver pattern when the field is present, and keep the `kind: tool` ban;
  - reword the field's description: present only when a redaction policy was applied to the inputs;
  - bump the highest known MINOR in README §1, and update the retro-author profile text (README §9.6) so it no longer requires the field.
- **Validator side: WI-22b (Legolas, Lane F).** The C# records and the validator accept the new MINOR (INV-VER-1's highest known MINOR), treat the field as optional for `retroAuthor`, and keep the other producer rules. Legolas owns it because he owns the validator (WI-04); Gandalf owns the schema text.
- **Cases:** WI-10 (f) (Samwise).
- **Depends on:** WI-04. WI-22b depends on WI-22.
- **Blocks:** WI-19 (e), WI-20 and WI-21 depend on WI-22 and WI-22b.
- **Acceptance:**
  - (a) The schema, README and example agree, and the ECMA (ajv) and .NET engines accept and reject the same WI-10 (f) vectors (RA-4).
  - (b) Every existing WI-10 case still has its recorded result.
  - (c) Elrond's single review pass. Because the validator changes, RA-1 and RA-2 apply to WI-22b's rule changes.

### WI-R1: Redaction engine and types (Galadriel, Lane C) [delivered; dormant (redaction deferred)]
- **Status (CLI-first):** merged and kept; no command calls it. The text below is the delivered scope, kept for reference.
- **Deliverables:** the new pure, BCL-only `PrTooling.Redaction` project (ADR-0001 §2), containing:
  - **Types:**
    - `RedactedText` (internal constructor; it carries text, records and policy version);
    - `RedactionRecord` `{ path, side, line, startCol, endCol, category, severity, detectorId, placeholderId }`; `startCol` and `endCol` are engine-internal and never persisted, logged or shown (redaction-spec §7 as amended on the WI-R2 branch; WI-09 debug capture);
    - `SecretFinding` (the redaction-spec §6 finding shape);
    - `RedactionContext`, `Severity` and the `RedactionPolicyVersion` constant `"1.0.0"`.
    - **No type has a value, prefix, suffix, length or hash-of-value member.**
  - **Engine:**
    - the algorithm in redaction-spec §4, with scan-only and redact modes;
    - the placeholder and HMAC id from §2, with the key passed in as bytes;
    - diff-aware line handling;
    - merging of overlapping spans;
    - the limits in §3.9;
    - fail-closed behaviour;
    - a line-count assertion.
  - **Detectors:** §3.1 (PEM), §3.2 (provider tokens), the §3.7 allowlists (emulator keys stored as SHA-256 hashes from WI-14) and the §3.8 file-exclusion classifier.
  - `IRedactionKeyProvider` (the interface only). The file-backed implementation that creates `.prtool/redaction.key` with mode 0600 lives in `PrTooling.Cli` and is delivered by WI-07s-a.
  - The types were published in the first PR (delivered). One intended consumer, WI-08, is retired.
- **Depends on:** WI-01.
- **Acceptance:** redaction-spec §8 cases 1–6, 8, 9, 14–17, 19, 29–34, 36 and 40 (construction clauses: `RedactedText` declared only in `PrTooling.Redaction`, sealed non-record class, no public, protected or `init` member that sets its text; R3-3) pass (written by Samwise in WI-R3), and Faramir signs off. Cases 8, 9 and 15–17 exercise §3.2 detectors and the §3.7 lockfile allowlist, which this item delivers. Case 35 needs the §3.3/§3.4 detectors and is accepted under WI-R2. Case 37 (fail closed: no HTTP request, cache or debug file) needed the LLM client and cache; both are retired (WI-08, WI-09), so case 37 has no home unless redaction returns with an egress point.

### WI-10: Validator invariant cases (Samwise, Lane D)
- **Deliverables:** data-driven cases under `fixtures/synthetic/validator/` (README §9). Every `INV-*` code the validator checks gets at least one positive and one negative case (consumer rule INV-RS-4 is exempt: no document can violate it, README §8). Include these edge cases:
  - a selection on a span boundary, and a selection on an empty side;
  - a file-unit change with a selection;
  - a group cycle, a sibling order clash, and parent-and-child double listing;
  - bare-link trailing punctuation;
  - a `?side=base` link to an added file;
  - a cross-PR `pr://` link;
  - lowercase percent-encoding (which is accepted);
  - a fingerprint mismatch;
  - schema-ruling follow-ups (README §2, §9.2): an anchor path ending in '/' gives INV-SCHEMA; a root with `schemaVersion` "2.0" then "1.0" gives INV-SCHEMA only (no INV-VER-1); a duplicated non-version key gives INV-SCHEMA.
- **Depends on:** WI-01. The case data does not depend on C# types, so it can start on day 1. It informs WI-04.
- **Acceptance:**
  - (a) A test enumerates the codes and checks that each has both a positive and a negative case.
  - (b) All diffs are synthetic.
  - (c) All cases are green once WI-04 lands.
  - (d) Malformed-input ruling (README §9.2, §9.5): the case.json loader reads an optional `"malformed": true`. The harness applies the §9.2 well-formedness definition to the raw file bytes (strip one BOM, `Utf8.IsValid` on the rest, exactly one value, depth 64), not `File.ReadAllText` plus `JsonDocument.Parse`, because `ReadAllText` replaces invalid UTF-8 and strips the BOM. A case without the flag must be well formed; a flagged case must be malformed, its `expected.json` must hold exactly one entry with code INV-SCHEMA (pointer `""` if given), and it must not be positive. New cases: `ver-1-truncated-unsupported-version` (`{"schemaVersion":"2.0",`), `schema-trailing-junk-after-object`, `schema-two-root-values`, `schema-empty-input`, and `schema-invalid-utf8-in-string` (`schemaVersion` "2.0" with byte `FF` inside a string value).
  - (e) WI-04 contract points (README §9.2 stage 2, INV-KIND-1, §9.3; Gandalf rulings 88dc199e, Elrond RC-2 2026-12-11). New cases:
    - surrogate escapes at `schemaVersion` "1.0": a lone high (`\ud800`), a lone low (`\udc00`) and a reversed pair (`\udc00\ud800`) each give INV-SCHEMA at `""`; a lone high at "2.0" gives INV-VER-1 only; a valid pair (`\ud83d\ude00`) at "1.0" is positive;
    - a nested duplicate member at "2.0" (`{"a":1,"a":2}` inside a non-root object) gives INV-VER-1 only;
    - typed-value negatives, each INV-SCHEMA at the value's pointer: integers `7.0`, `7e0` and `2147483648`; date-times that are date only, have no offset, have no seconds, use `24:00:00`, use a lowercase `t`, have an 8-digit fraction, use offset `+14:01`, or have year `0000`;
    - a binary added file (`oldPath` `/dev/null`): `kind: add` on its file unit is positive, and `kind: delete` gives INV-KIND-1;
    - a group cycle through a duplicated `parentId` gives INV-ID-1 only (no INV-GRP-3);
    - a comment whose `inReplyToId` names a duplicated comment id gives INV-ID-1 only (no INV-LNK-3).
  - (f) WI-22 cases (Samwise writes them; WI-22b's implementer, Legolas, does not, RA-6). Added after WI-22 merges:
    - `kind: retroAuthor` with `model` and `promptVersion` and **no** `redactionPolicyVersion`, at the new MINOR: positive;
    - `kind: retroAuthor` with `redactionPolicyVersion` `"1.1.0"`: positive (still accepted);
    - `kind: retroAuthor` with `redactionPolicyVersion` `"none"`: INV-SCHEMA at the field's pointer (the semver pattern still applies when present);
    - `kind: retroAuthor` without `model` or without `promptVersion`: INV-SCHEMA (those stay required);
    - `kind: tool` with `redactionPolicyVersion`: INV-SCHEMA (unchanged);
    - the same story with `schemaVersion` above the validator's highest known MINOR: INV-VER-1.

### WI-11: Property and round-trip tests (Samwise, Lane D)
- **Deliverables:** CsCheck generators for diffs, stories, anchors and interval sets. Properties:
  - P1: refs and fingerprint are deterministic and unique within any generated diff. Rewriting line content without changing the shape leaves them unchanged.
  - P2: the number of line units equals the number of `+`/`-` lines.
  - P3: `pr://` round-trips both ways.
  - P4: IntervalSet laws hold and INV-RS-1 holds after every operation.
  - P5: serialisation is byte-stable and its output is schema-valid (test-only validator, ADR-0001 Q7).
  - P6: `baseline(diff)` is always valid.
  - P7: mutations produce the expected codes (COV-1, COV-2, GRP-8).
  - Commit failing seeds as regression cases.
- **Depends on:** WI-02, WI-03 and WI-04a (P1-P5 start after WI-04a merges, because it removes `Core.Diff.DiffSide`); WI-04b for P6 and P7, which wait for it.
- **Acceptance:** runs in CI in under 30 s with a fixed budget.

### WI-12: Golden tests (Samwise, Lane D)
- **Deliverables:**
  - (a) Verify snapshots of the parsed diff and baseline story for each synthetic fixture. These are committed and run in CI.
  - (b) A `LocalOnly` suite over `fixtures/raw/`. Its outputs go to `.prtool/golden/` and are **never committed** (Q-M0-2). It asserts zero parse errors and a valid baseline per snapshot.
- **Depends on:** WI-04b, WI-07.
- **Acceptance:** CI is green; the local suite is green on all snapshots; `git status` is clean afterwards.

### WI-14: Residual security inputs (Faramir, Lane E)
- **Status:** delivered and merged (the field allowlist is live in WI-06; the emulator hashes are used only by the dormant redaction engine).
- **Already delivered:** `docs/security/threat-model.md` and `docs/security/redaction-spec.md`.
- **Remaining deliverables:**
  - (a) A per-endpoint **field allowlist** for every snapshot JSON file (which GitHub fields are kept). Gimli implements it in WI-06/07.
  - (b) SHA-256 hashes of the known-public emulator values for redaction-spec §3.7.
  - (The former items (c), O-1 confirmation, and (d), post-review rule confirmation, are done: the user approved O-1 and Faramir confirmed the rule. See `.squad/decisions.md`.)
- **Depends on:** WI-01 (the gitleaks scan used in acceptance (b)). Items (a) and (b) block WI-06/07 and WI-R1 respectively.
- **Acceptance:**
  - (a) The field allowlist has one entry for every snapshot JSON file named in WI-06 (`pr.json`, `commits.json`, `pr-raw.json`, `reviews.json`, `review-comments.json`, `issue-comments.json`, `post-review-commits.json`), naming the gh endpoint it comes from and each kept field by its JSON path. No entry uses a wildcard. No email field (for example `commit.author.email`, `commit.committer.email`) is allowed. Gimli confirms in the WI-06 PR that it can be implemented as written, and WI-06 acceptance (h) tests it.
  - (b) The emulator list has one entry per value named in redaction-spec §3.7 (Azurite / Storage Emulator account key, Cosmos DB emulator key, `UseDevelopmentStorage=true`, `devstoreaccount1`). Each entry is a lowercase 64-character hex SHA-256 with a link to the Microsoft documentation page the value was taken from. No value appears as a literal, and gitleaks reports nothing on the delivered file. WI-R1 consumes the hashes. (Redaction-spec test 28 is accepted under WI-R2, not here: it cannot pass when WI-14 is delivered, because WI-14 blocks WI-R1.)
  - (c) Elrond's gate (WI-16) passes on the PR that delivers (a) and (b).

### WI-15: Security sign-off (Faramir)
- **Scope (one pass per item):** the PRs for WI-01 (gitleaks choice and configuration, CODEOWNERS, fixtures path check), WI-05, WI-06, WI-07 (including the two-commit git fallback) and WI-20 (the authoring-session allowlist, the bypass probes and the leak rule).
- **Acceptance:** an explicit approve or reject on each, citing the threat-model rule (or ADR-0002 for the leak rule).

### WI-16: Review gate (Elrond)
- **Scope:** every M0 PR. The checklist is the threat model's per-PR checklist plus:
  - no secret-shaped literals; no LLM client, model credential or `ANTHROPIC_*` reference anywhere in prtool;
  - nothing committed under `fixtures/` except `fixtures/synthetic/`;
  - architecture tests never weakened;
  - no INV case deleted or loosened without a schema README change approved by Gandalf;
  - no path from eval-only types to anything author-facing;
  - lock files updated together with `Directory.Packages.props`;
  - CI green.
- **Acceptance:** each PR has a verdict that references the checklist. **One pass per work item**, no multi-round requirement; extra rounds and mutation tables apply only to the validator.

### WI-17: M0 exit check (Gandalf)
- **Deliverables:** an exit note appended to this file mapping each §4.5 criterion to its evidence. The note records the user's 5-PR benchmark fetch run (WI-07 acceptance (a), run after WI-07 merges): for each PR, success, diff parsed, file count matching GitHub, `diffSource` method and exit code (0 or 10), matching the section 4 row. The evidence contains no private content: it names no benchmark repository, PR number or title, or internal host (it refers to "the 5 benchmark PRs listed in `docs/private/benchmark.md`").
- **Depends on:** everything above.

## 4. Mapping to PLAN §4.5 exit criteria

| §4.5 criterion | Satisfied by | Evidence |
|---|---|---|
| `prtool fetch` works on the benchmark-core PRs (user decision 2026-12-09: the 5 benchmark PRs listed in `docs/private/benchmark.md`; the other candidates are optional for M0) | WI-05, WI-06, WI-07 | 5/5 core snapshots; file counts match GitHub; `diffSource` recorded (gh or git fallback) |
| every diff line maps to a `Change` | WI-02, WI-04, WI-04b, WI-12, WI-19 | baseline story valid (INV-COV-1/2) for every snapshot; `prtool coverage` shows 100% |
| `PrStory` schema validates | schemas, WI-03, WI-04, WI-10, WI-11, WI-22, WI-22b | examples valid; P5; all INV cases green |
| unit tests green | WI-01 CI and all test items | CI on `main` |
| one benchmark PR taken end to end by the host agent (replaces "one end-to-end LLM call") | WI-18, WI-19, WI-20, WI-21 | a valid story with 100% coverage on one real PR, authored by the user's approved agent from `prtool hunks --json`; model and instruction-file SHA recorded; `docs/experiments/EXP-01-story-grouping.md` |
| (§4.3) startup check, clear errors | WI-05 | fake tests; a manual run with gh logged out |
| (§4.3) leak rule enforced for the authoring session | WI-18, WI-20 | canary eval-only text never appears in prtool output (stdout, stderr, exit messages); allowlist test and bypass probes; Faramir sign-off |

## 5. Risks

- **Gimli is still the bottleneck.** (WI-22 and WI-22b are Gandalf's and Legolas's, so they add nothing to Gimli.) Gimli owns WI-01, 02, 05, 06, 07, 18 and 19 (WI-04a, 04 and 04b are Legolas's). Retiring WI-07s removes the heaviest item, and WI-18 and WI-19 are small, but the critical path to WI-21 runs through Gimli (WI-06, WI-07, WI-18, WI-19) and needs Legolas's WI-04 before WI-19. Mitigations:
  - WI-03 has moved to Legolas (user decision, 2026-12-09);
  - run Lanes A and B in parallel;
  - Samwise's WI-10 data de-risks WI-04;
  - if WI-19 slips, WI-21 can start with `prtool validate` alone (it already reports coverage violations).
- **Cross-lane hand-off:** WI-19 needs WI-04 from Legolas, and WI-04 (f) needs WI-06 merged. WI-20 (Galadriel) needs the WI-18 and WI-19 output formats, so Gimli publishes the JSON shape of both in an early PR.
- **Experiment control is weaker.** The host agent's model, prompt handling and temperature are outside our control. Every result records the model and the instruction-file SHA (ADR-0002); reruns compare like with like.
- **Leak rule is a configuration, not a type.** The authoring session has its own file and shell access, and a deny list alone is bypassable. WI-20 ships an allowlist, a test of the example settings and bypass probes; WI-21 checks a transcript; Faramir signs off. Copilot is not permitted for authoring until WI-20 shows an equivalent control.
- **Unconfirmed assumption:** "if an engineer may view the PR and use `gh`, their approved agent may read it" is the user's assumption, and by itself it is not a data-protection basis. ADR-0002's conditions (a) to (f) must hold, with a written confirmation or a named risk owner, before WI-21 (PLAN §11).
- **Schema:** `producer.redactionPolicyVersion` is required for `retroAuthor` producers but redaction is deferred (PLAN §11.6). Tracked as WI-22 and WI-22b; WI-19 (e), WI-20 and WI-21 depend on them. No interim value is stamped.
- **Large diffs:** GitHub may truncate them (expected for the largest benchmark PRs). The read-only git fallback in WI-07 handles this; the manifest records the method.
- **Missing local configuration:** every command that needs an allowlist fails closed until the user creates `prtool.local.json` from `prtool.example.json` in the prtool solution root, or passes `--config` (WI-05). This is deliberate: the code ships no defaults.
- **Bugbot delimiters** are not yet known. Stripping fails closed.
- **Real secrets in a PR:** an incident path, not a tooling one. There is no fetch-time scan in M0; the engineer already has access to the PR. The scan returns with redaction if the assumption is not confirmed.
- **The HunkRef depends on the generator.** That is acceptable for experiments (Q-M0-4).

## 6. Open questions specific to M0

- Q-M0-1: Closed (user, 2026-12-09). The exit gate is the benchmark core of 5, listed in `docs/private/benchmark.md`. The other candidates are optional for M0. This matches Faramir's data-minimisation commitment (threat model §1.1: "benchmark core first").
- Q-M0-2: May artefacts derived from private PRs ever be committed? The plan assumes no.
- Q-M0-3: Closed. The post-review partition rule is decided in WI-06 and Faramir has confirmed it (`.squad/decisions.md`). The "at or after `T`, compared as UTC instants" amendment is recorded in `.squad/decisions`.
- Q-M0-4: What is the canonical diff recipe for real authoring agents? Deferred to the M1 ADR on where `PrStory` lives (PLAN §11.2).
- Q-M0-5 (T-EV-3, M1): for PRs with long review histories (the long-history benchmark PR), should the retro-author work against the diff at the last commit before the first review? This needs a second snapshot diff. Deferred to M1, but WI-06 records `firstReviewAt` so it stays possible.

## 7. Deferred (explicitly not M0)

- Redaction as a filter in `prtool fetch` (WI-07s-a, WI-07s, WI-R2, WI-R2b, the rest of WI-R3): deferred, may return (`docs/security/redaction-spec.md`). The merged engine (WI-R1) stays.
- Retired by ADR-0002: the in-process Authoring project, the LLM client and everything around it (WI-08, WI-09), and the `Scoring.Judge` LLM judge.
- Scoring: `PrTooling.Scoring`, deterministic, the primary metric, run by the engineer outside the authoring session (M1). A judge, if wanted, is the host agent in a separate session.
- Forward note for the instruction file (T-PI-4): untrusted PR content is treated as data, stated in the instruction file (WI-20).
- Heuristics classifier; Analysis and Roslyn.
- Web.Api and both viewers (M1; ADR-0003 comparison criteria; loopback binding and CSP per Faramir).
- ReviewState persistence and re-mapping (M2); tours UI (M3).
- DAP and trace capture with E6 redaction (M4). Trace narration is approved (O-3) for locally run tests against emulators only, with every redaction-spec safeguard.
- SQLite, Aspire, GitHub write-back.
- `--profile retro-author`; cross-PR links; anchors outside the diff; column anchors.

## 8. Deferred advisories

Elrond's review and re-review of the M0 design set (2026-12-09) raised advisories as well as required changes. Each one is listed below as adopted or deferred. Deferred items are not M0 acceptance criteria until the coordinator schedules them.

**Adopted:**

- `*.diff -text` and `*.patch -text` in `.gitattributes` (WI-01 no longer needs to request it).
- `*.der` and `*.crt` in the key-material list in `.gitignore`.
- The missing WI-13 is explained in section 2.
- Re-review A2: the WI-07 file-count check uses `changed_files` from `gh api repos/{o}/{r}/pulls/{n}`, not `gh pr view --json files` (WI-07).
- Re-review A3: the gitleaks CI checkout uses `fetch-depth: 0` (WI-01, ADR-0001 §8).
- Re-review A4: the git wrapper sets `-c core.hooksPath=<empty dir>` on every invocation (WI-07, threat model T-CR-7).
- Re-review A5: `.github/CODEOWNERS` also covers `.gitignore`, `.gitattributes` and `.github/CODEOWNERS`, with a placeholder owner until the user names one (WI-01).
- Re-review A6: "Faramir signs off" is in WI-01 acceptance (i).
- Re-review A7: withdrawn with WI-08 (ADR-0002). prtool reads no `ANTHROPIC_*` variables.

**Deferred, from the first review:**

- Give `author-visible/` its own `prRef` and policy version, so the author path never reads the root `manifest.json`.
- Move eval-only snapshot writing out of `PrTooling.Store` (into `Store.Evaluation` or `Cli`).
- Add a DI test that the authoring command path never resolves `IEvaluationSnapshotReader`. (Adopted for `hunks` in WI-18 (d).)
- Add "PR body edited after review stays author-visible (flag only)" as an explicit T-EV-2 residual.
- Define how a bare-diff validator run (no snapshot) reports that INV-DIFF-3 was not checked.
- Consider making `model` required for `producer.kind` `"author"`.
- Decide on a pre-commit hook for `fixtures/raw/` paths. (The CI check is now adopted in WI-01 via RR3.)

**Deferred, from the re-review (A1 residuals):**

- `.squad/decisions.md` still says "after T" for the post-review rule until Bilbo's ">=" inbox decision is merged by the Scribe.
- Resolved 2026-12-10 (WI-00): the tracked `docs/PLAN.md` §4.4 now shows `fixtures/raw/<owner>/<repo>/<n>/`. The user's private original in `docs/private/PLAN.md` is unchanged.
- CODEOWNERS owner names are pending from the user (placeholder in WI-01).
