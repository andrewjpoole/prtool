# M0 plan: foundation (Exp 0)

- Owner of this plan: Gandalf. Status: proposed, 2026-12-09. Revised by Bilbo (assigned successor) on 2026-12-09 to clear Elrond's review (R1–R10) and apply the user's later decisions (WI-03 to Legolas, 5-PR exit gate, git fallback, GitHub Actions, Claude Code LLM configuration). Revised again by Gimli (assigned successor) on 2026-12-09 to clear Elrond's re-review (RR1–RR5) and adopt re-review advisories A2–A7. Revised by Bilbo on 2026-12-10 for the public repository (WI-00): benchmark specifics moved to the untracked `docs/private/benchmark.md`, and allowlists moved to the local configuration file `prtool.local.json`. Revised by Gandalf (assigned successor) on 2026-12-10 to clear Faramir's WI-00 BLOCK (F1, F2) and Elrond's WI-00 REJECT (H1–H5): configuration location rule and file checks (WI-05), distinct test values, WI-08 depends on WI-05, model taken from the environment only. Revised by Gandalf on 2026-12-11 for wave 2: WI-04 (with WI-04a and WI-04b) moves to Legolas (user decision), new WI-R2b, denylist loading and one shared `Redactor` in WI-07s, Faramir's WI-06 advisories in WI-07/WI-07s, and retro rules RA-1 to RA-6 in §1. Revised by Bilbo (assigned successor) on 2026-12-11 to clear Faramir's wave-2 BLOCK (R1–R4) and Elrond's wave-2 REJECT (P1–P4), with their advisories: new WI-07s-a (key provider, canonical `.prtool` check, denylist loader defined by `ENOENT` on a no-follow open, a `Redactor` factory that takes no terms, IL-level architecture test), plain `--paginate` in WI-07, line-only debug captures and denylist audit fields in WI-09, the 5-PR run recorded in the WI-17 exit note, and the critical path in §2.
- Sources of truth:
  - Goals: `docs/PLAN.md` §4 and §10.
  - Architecture: `docs/adr/ADR-0001-solution-layout-and-stack.md`.
  - Contract: `docs/schema/` (the README invariants are normative).
  - Security: `docs/security/threat-model.md` and `docs/security/redaction-spec.md` (Faramir).
- Gate: PLAN §4.5 exit criteria (mapping in section 4).
- Not regulatory guidance. These outputs are review aids only (PLAN §8, threat model §1 FCA note).

## 1. Ground rules for every work item

- One branch per work item (`m0/wi-NN-<slug>`), a small PR, and Elrond's gate (WI-16) before merge. Trunk-based: rebase on `main` and merge quickly.
- Each item has exactly **one owner**. Reviewers are listed separately and do not co-own.
- CI never touches `gh`, a git remote of the benchmark repo, the LLM, `fixtures/raw/` or `.prtool/`. Tests that need them are `LocalOnly` and skip when their prerequisites are missing.
- Committed test data lives only in `fixtures/synthetic/`. Fake secrets are built at runtime by a seeded `FakeSecretFactory`, never written as literals (redaction-spec §8).
- Never commit anything from `fixtures/raw/` or `.prtool/`, or anything derived from a real snapshot, without a recorded user decision. Never log tokens or keys. Never shell out through a shell; use `ProcessStartInfo.ArgumentList`.
- Any item that touches fixtures, redaction or LLM egress also needs Faramir's sign-off (WI-15), in addition to Elrond's. The threat model's per-PR checklist applies to every PR.
- `main` has an initial commit (approved by the user, 2026-12-09), so branches can be cut. Agents may commit on their own work-item branch (user directive, 2026-12-09). Merging to `main` waits for Elrond's gate (WI-16), and nothing is pushed without an explicit user instruction (coordinator working rules).
- **Public repository** (user decision 2026-12-10): tracked files never name the benchmark repository, its PRs (numbers or titles), internal hostnames (including the LLM gateway host) or internal people or teams. Those live only in the gitignored `docs/private/` (`docs/private/benchmark.md`). The repository and LLM host allowlists come only from the gitignored `prtool.local.json` (WI-05); the code ships no defaults for either.
- Never print, log or copy the values of `ANTHROPIC_CUSTOM_HEADERS` or any token. Agents never read `.env` or `.env.*` files (the user has applied deny-read rules; threat model T-AG-1).
- **Retro rules RA-1 to RA-6** (M0 build round 1 retrospective, 2026-12-11; standing for every PR and every brief; Elrond and Faramir enforce them at review). They live here and in `.squad/decisions`, not in GitHub issues (user decision 2026-12-11).
  - **RA-1 Mutation table is an author deliverable.** The PR description lists every rule the PR claims (each spec clause, decision item, acceptance bullet and "Also" bullet). Each row gives the mutant (delete, invert, widen or narrow) and the test that kills it. A mutant that fails to build is invalid, never a kill. Equivalent mutants are named and justified. Reviewers re-run a sample of rows.
  - **RA-2 Rule-isolating inputs over the full rule domain.** Each row's killing input is caught only by the rule under test (no masking by a broader rule). A rule over an enumerated domain (list members, base/head, given/resolved path, nesting depth, added/removed/context) gets one row per member.
  - **RA-3 Parse what you check, fail closed.** Every parser or classifier of untrusted or security-relevant input has an explicit Unknown outcome treated as the most restrictive result, recognises input by full structural shape (never by prefix), and accounts for every row or line (otherwise an error). Each such parser has a test with an unrecognised input that must be refused, excluded or scanned.
  - **RA-4 Verify in the consumer's engine.** The PR names the consumer of each check and verifies it in that engine: schema regex in ECMA (ajv 8, `u` and non-`u`); a .NET or Python port of a schema regex anchors with `\z` and re-runs the same vectors; JSON Schema lengths count code points; path security decisions use the canonical path from the opened handle, not the spelled path. Cross-engine vectors are committed as test data.
  - **RA-5 Owner and dependency check for every "implemented in / owned by WI-x" claim.** Before hand-back the author confirms that WI-x's Depends on lists every input the rule needs, that WI-x's deliverable or acceptance text names the rule, and that WI-x has exactly one owner. If any check fails, the author routes a plan amendment to Gandalf in the same PR.
  - **RA-6 The independent oracle differs from the author.** Where a spec has a numbered test suite (redaction-spec §8, the validator corpus), someone other than the implementer writes the cases.

## 2. Dependency graph and parallel lanes

```
                                       WI-01 scaffold + CI (Gimli)
   +---------------+----------------+-----------------+------------------+-----------------+
   |               |                |                 |                  |                 |
 Lane A (Gimli)  Lane F (Legolas) Lane B (Gimli)   Lane C (Galadriel)  Lane D (Samwise)  Lane E (Faramir)
 WI-02 diff,     WI-03 types,     WI-05 read-only  WI-R1 redaction     WI-10 validator   WI-14 residual
  HunkRef,        URIs,            gh wrapper       engine + types      cases (data,      security inputs
  fingerprint     IntervalSet      + gh check       (publish types      day 1)            (field allowlist,
       \              |           WI-06 snapshot     first)            WI-R3 redaction    emulator hashes;
        \         WI-04a Core      store + manifest WI-R2 detectors     tests (cases from  needs WI-01 for
         \         reconcile       + findings file   §3.3-3.6           spec, day 1)       gitleaks)
          +------> WI-04 validator WI-07s-a key      WI-R2b PEM context WI-11 property +
                   (needs 02, 03,   provider, .prtool + base64 runs      round-trip
                    04a; (f) needs  check, denylist,  (needs R2)         (P1-P5 need 04a)
                    WI-06)          Redactor factory WI-08 LLM client   WI-12 golden
                   WI-04b baseline  (needs 05, R1,    (needs R1 types;   (needs 07, 04b)
                                     R2)              acceptance needs
                                    WI-07 fetch       WI-05 loader and
                                    (+ read-only      WI-07s-a factory)
                                     git fallback)   WI-09 cache, cost,
                                    WI-07s secret     audit, capture
                                    scan, exit 10     (needs 08, R2,
                                    (needs 07,        07s-a and 07s
                                     07s-a)           from Lane B)
          WI-15 security sign-offs (Faramir) | WI-16 review gate (Elrond) | WI-17 exit check (Gandalf)
```

| Lane | Owner | Items | Notes |
|---|---|---|---|
| A | Gimli | WI-02 | WI-04 and WI-04b moved to Lane F (user decision 2026-12-11). |
| F | Legolas | WI-03, WI-04a, WI-04, WI-04b | WI-03 moved from Gimli by user decision (2026-12-09). WI-04a, WI-04 and WI-04b moved from Gimli by user decision (2026-12-11); Gimli reviews them, because they build on Core. WI-04a is the first PR and merges before the rest of WI-04; WI-11 P1-P5 wait for it. |
| B | Gimli | WI-05, WI-07s-a, WI-06, WI-07, WI-07s | Critical path to the exit gate. WI-07s-a (file-backed redaction key provider, canonical `.prtool` check, denylist loader, the `Redactor` factory and the one shared instance that fetch, WI-08 and WI-09 use) needs only WI-05, WI-R1 and WI-R2, so Gimli lands it as soon as WI-R2 merges, ahead of WI-06/WI-07 if needed. WI-07s needs WI-07 and WI-07s-a. |
| C | Galadriel | WI-R1, WI-R2, WI-08, WI-R2b, WI-09 | Serial. WI-08 starts on the WI-R1 types once WI-R2 is in review, and receives `llm.allowedHosts` and the `Redactor` as options; its acceptance needs the WI-05 configuration loader and the WI-07s-a factory from Lane B. WI-R2b starts after WI-08 starts and must merge before WI-17. WI-09 also needs WI-07s-a (key provider, shared `Redactor`, denylist hash and count) and WI-07s (fetch-scan pipeline) from Lane B. |
| D | Samwise | WI-10, WI-R3, WI-11, WI-12 | WI-10 and WI-R3 start on day 1. WI-R3 also writes the new §8 cases that WI-R2b's §3.1 amendment adds (RA-6). |
| E | Faramir | WI-14, WI-15 | WI-14 needs WI-01 (gitleaks). WI-14 (a) blocks WI-06/07; (b) blocks WI-R1. |
| Gates | Elrond, Gandalf | WI-16, WI-17 | |

With WI-04 moved to Legolas, Lane A has no open item after WI-02, so Gimli works one lane (B). Lane B (WI-06, WI-07, WI-07s) is still the main schedule risk (section 5).

**Critical path** (longest dependency chain to the exit check): WI-01 → WI-R1 (types) and WI-14 (a) → WI-06 → WI-07 → WI-07s → WI-09 (test 38 uses the WI-07s pipeline) → WI-17. The user's 5-PR fetch run (WI-07 acceptance (a)) sits between WI-07s merging and WI-17, which records it. The `llm ping` criterion is off this path: WI-R1 → WI-R2 → WI-07s-a (with WI-05) → WI-08 acceptance. WI-R2 → WI-R2b → WI-17 runs alongside.

There is no WI-13. The number is unused; the other items keep their numbers so that references from the threat model, the redaction spec and `.squad/decisions` stay valid.

## 3. Work items

### WI-01: Solution scaffold and CI (Gimli)
- **Deliverables:**
  - `global.json` (exact 10.0.x SDK, `latestPatch`).
  - `Directory.Build.props` and `Directory.Packages.props` per ADR-0001 §5.
  - `nuget.config` (`<clear/>`, nuget.org only, package source mapping).
  - `.editorconfig`.
  - The solution with the M0 projects from ADR-0001 §2 (Core, Redaction, GitHub, Store, Store.Evaluation, Llm, Cli, plus their test projects and Architecture.Tests), each holding only a placeholder.
  - `packages.lock.json` for every project.
  - `.github/workflows/ci.yml` per ADR-0001 §8: actions pinned by SHA, `permissions: contents: read`, no secrets, and the gitleaks step (pinned, checksum-verified CLI, `gitleaks git --redact`). The checkout step uses `fetch-depth: 0`, so gitleaks scans the full history rather than one commit.
  - A **fixtures path check** in CI (T-PII-1): the build fails if any tracked file under `fixtures/` (`git ls-files fixtures/`) is outside `fixtures/synthetic/` and is not `fixtures/README.md`. It reads the git index only, never the working tree. (A pre-commit hook for the same check is deferred; see section 8.)
  - `.gitleaks.toml` (default rules) and a documented local script that runs the same pinned gitleaks version (`--staged` as an optional pre-commit hook, full history before a push). It scans git content only, never the working tree, so it never reads `fixtures/raw/` or `.prtool/`.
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
    - `Authoring` must not reference `Store.Evaluation`, `Scoring`, `Scoring.Judge` or `GitHub`;
    - `Web.Api` must not reference `Scoring.Judge` (nor `Store.Evaluation` unless an evaluation endpoint is agreed);
    - `Scoring` (deterministic) must not reference `Llm` or `Scoring.Judge`;
    - `Scoring.Judge` may reference `Core`, `Store`, `Store.Evaluation`, `Redaction` and `Llm`; it must not reference `Authoring`, `Web.Api`, `Scoring` or `GitHub`, and no project other than `Cli` may reference it;
    - the leak-guard rules are checked over transitive solution references.
    The judge's "only `RedactedText` leaves" rule is covered by the existing `Llm` rule (no public `string` prompt overload; redaction-spec test 40).
    Redaction-spec test 40's ADR §4 reference clauses (Authoring has no eval-only reference, no public `string` prompt overload in `Llm`, `Redaction` grants `InternalsVisibleTo` only to `PrTooling.Redaction.Tests`, `Redaction` references only the BCL) are accepted here; its `RedactedText` construction clauses are accepted under WI-R1 (user override 2026-12-09, Elrond R3-3).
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
    - (iii) One model per schema rule in Core: collapse `Core.Diff.DiffSide` onto `Core.Model.Side` (schema `$defs/side`), and the WI-02 parser's path check onto `RepoPath.IsValid`. `PrTooling.Redaction` keeps its own `DiffSide`, because it is BCL-only and references no other project (ADR-0001 §4); WI-07s maps between the two explicitly at the fetch-scan boundary.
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
- **Purpose:** satisfies PLAN §4.5 "every diff line maps to a Change" before any LLM producer exists.
- **Deliverables:** `prtool story baseline <snapshot-dir>` writes `.prtool/stories/<owner>/<repo>/<n>/baseline.json` (gitignored). The story has:
  - `producer.kind = tool`;
  - one change per hunk or file unit (no selection, no class, kind derived from the units);
  - all changes in `ungroupedChangeIds`;
  - no comments and no tours.
- **Depends on:** WI-04.
- **Acceptance:** the baseline story is valid for every fetched snapshot (WI-17). Property P6 is covered in WI-11.

### WI-05: Read-only gh wrapper and gh startup check (Gimli, Lane B)
- **Deliverables:**
  - An `IProcessRunner` and a real implementation: argument list, no shell, timeout, cancellation, bounded output, and the environment `GH_PROMPT_DISABLED=1`, `NO_COLOR=1`, `GH_PAGER=`.
  - **Read-only by construction** (T-CR-3):
    - a subcommand allowlist (`auth status`, `pr view`, `pr diff`, `api`, with `api` limited to GET);
    - reject `-X`/`--method` values other than GET, `-f`/`-F`/`--input`, and `graphql`;
    - a repository allowlist read from `allowedRepositories` in `prtool.local.json` (below). There is no default in code.
  - **Local configuration loader** (user decision 2026-12-10; ADR-0001 §2.1), used by WI-05, WI-07 and WI-08:
    - It lives in `PrTooling.Cli` (the composition root), which passes the values to `PrTooling.GitHub` and `PrTooling.Llm` as options; neither library reads files.
    - **Location rule (ADR-0001 §2.1; threat model T-CR-8):** `--config <path>` if given; otherwise `prtool.local.json` in the prtool solution root, the nearest directory at or above `AppContext.BaseDirectory` that contains `PrTooling.slnx`; otherwise fail closed and ask for `--config`. The loader never uses the current directory or `git rev-parse`, and no environment variable names the file. That file is gitignored. The committed `prtool.example.json` is the template, with placeholder values only.
    - **File checks:** refuse a resolved path with a `fixtures` or `.prtool` directory in it, a symbolic link, or (on Unix) a group- or other-writable file.
    - **Test seam:** the loader takes the start directory for the solution-root search and the optional `--config` value as inputs, and has no current-directory input. Production passes `AppContext.BaseDirectory`; tests pass a temporary directory holding a stub `PrTooling.slnx`.
    - Keys (closed set; an unknown key is an error): `allowedRepositories` (array of `owner/repo`; the gh wrapper and the WI-07 git fallback) and `llm.allowedHosts` (array of bare hostnames; WI-08).
    - **Visibility:** every command that uses an allowlist prints one stderr line before its first gh, git or LLM call: the config file path, its SHA-256 and the values of the keys it uses.
    - **No defaults in code.** No environment variable can set or extend either list.
    - **Fail closed:** a missing or unreadable file, a file refused by the location rule or file checks, malformed JSON, an unknown key, a missing or empty list, an entry that is not a valid `owner/repo` or bare hostname (no scheme, path, port or whitespace), or a value left as the template placeholder (`your-org/your-repo`, `llm-gateway.example.com`) stops the command before any gh, git or LLM call. It prints one actionable line that names the file and the key and points to `prtool.example.json`, and exits with code 2. A command checks only the keys it needs (`fetch` needs `allowedRepositories`; `llm ping` needs `llm.allowedHosts`).
  - Input validation for `owner/repo#n` using the schema's `prRef` patterns.
  - A startup check (`gh --version`, then `gh auth status`) that prints one actionable line and no stack trace.
  - Our process never reads or holds the gh token, and never puts it on argv (T-CR-1, T-CR-2).
- **Depends on:** WI-01.
- **Acceptance:**
  - (a) Fake-runner tests cover: gh not installed, not authenticated, timeout, non-zero exit, pagination, and each forbidden verb or flag.
  - (b) Token-shaped strings in stderr are redacted before logging or exceptions. Use the WI-R1 redactor once it lands; until then, a stub that fails closed.
  - (c) The `gh.invoke` span carries the subcommand, exit code and duration, and no content.
  - (d) Faramir signs off.
  - (e) Configuration tests, using synthetic values only (`example-org/example-repo`, `gateway.example.net`; never the template placeholders as valid values) in a temporary directory:
    - a missing file, malformed JSON, an unknown key, a missing or empty `allowedRepositories`, an invalid `owner/repo` entry, the template placeholder `your-org/your-repo` and a repository not on the list each fail closed with one actionable line and exit code 2, and no gh or git process is started;
    - loader level for `llm.allowedHosts`: missing, empty, an invalid hostname (a value with a scheme, a path, a port, or whitespace) and the template placeholder `llm-gateway.example.com` each fail with exit code 2 and name `llm.allowedHosts`;
    - per-command key scoping: a file with only `allowedRepositories` loads for the `fetch` key set and fails (exit 2, naming `llm.allowedHosts`) for the `llm ping` key set; a file with only `llm.allowedHosts` does the reverse;
    - a positive path: a file with `example-org/example-repo` and `gateway.example.net` loads, and the stderr line shows the path, the SHA-256 and the values;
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
    - `redactionPolicyVersion`, the policy used for the fetch-time scan;
    - `emailsDropped: true`;
    - `firstReviewAt` and `bodyEditedAfterReview` (T-EV-2). `bodyEditedAfterReview` is nullable: `null` means unknown, and every consumer treats unknown as edited. Fetch is GET-only (T-CR-3), and the REST pull object has no body-edit time, so fetch writes `null` in M0 (WI-14 open item F-1, Faramir's option 1). Option 2, one fixed read-only GraphQL query, would need a T-CR-3 change and is out of M0 scope;
    - `files[]`, each with `{ path, partition: "author-visible" | "eval-only", sha256 }`;
    - `excludedFiles[]`, each with `{ path, side, reason }`.
  - `security-findings.json`: exactly the redaction-spec §6 format. No value field, ever.
  - `author-visible/`:
    - `pr.json`: title, and body with the Bugbot block stripped. The raw body is not stored here.
    - `diff.patch`: raw bytes, except that excluded text files get a **line-preserving** replacement: every hunk body line keeps its prefix character (`' '`, `'+'`, `'-'`), and its content becomes `[[REDACTED:EXCLUDED_FILE:<id>]]`. The `diff --git`, `index`, `---` and `+++` lines and the `@@` ranges stay unchanged. The text after the closing `@@` (git's function-context line) is replaced with the same `[[REDACTED:EXCLUDED_FILE:<id>]]` placeholder, because in a `.key` or `.pem` file git fills it from the private key. HunkRefs and the fingerprint do not use that text, so they are unaffected. This matches redaction-spec §3.8 and test 29 (agreed with Faramir). Binary files are already hunk-less in the diff.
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
  - `prtool purge` deletes `fixtures/raw/` and `.prtool/` (including the git-fallback repositories under `.prtool/git/` and `.prtool/redaction.key`) after confirmation (threat model §1.1 item 7).
  - JSON Schemas `docs/schema/snapshot-manifest.v1.schema.json` and `docs/schema/security-findings.v1.schema.json`, authored by Gimli and reviewed by Gandalf.
- **Depends on:** WI-01. Also needs the WI-R1 types (`SecretFinding`) for the findings file and WI-14 for the field allowlist.
- **Acceptance:**
  - (a) Architecture tests show that `Store` does not reference `Store.Evaluation` and that `Authoring` (once it exists) does not either.
  - (b) The author reader cannot read `../eval-only/x`.
  - (c) Path-traversal fixtures are rejected: `../`, absolute paths, `\`, NUL, symlinks.
  - (d) No email address appears in the author-visible JSON files (`pr.json`, `commits.json`) or in the manifest (tested with an email-detector pass). This matches redaction-spec E1: `author-visible/diff.patch` and `author-visible/files/**` are stored raw and are scan-only, so an email in code is reported (WI-07s), not removed. Email fields are never written (WI-14 (a) allowlist), and email text in the PR title and body and in commit messages is replaced by WI-07s (allowlist rule 5).
  - (e) File permissions are tested on macOS and Linux.
  - (f) The post-review rule is tested on synthetic timelines: no reviews; a review between commits; a rebased commit with an old author date and a new committer date; a commit timestamped exactly at `T` (eval-only); timestamps in different UTC offsets that are the same instant.
  - (g) The manifest's `diffSource` is written for both methods and validates against `snapshot-manifest.v1.schema.json`. The manifest writes `bodyEditedAfterReview` as `null` when unknown (always in M0, F-1), and `snapshot-manifest.v1.schema.json` permits `null` for it.
  - (h) Every written snapshot JSON file contains only fields on the WI-14 (a) field allowlist.
  - (i) Faramir signs off.

### WI-07: `prtool fetch <owner/repo#n>` (Gimli, Lane B)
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
    - the file exclusions in redaction-spec §3.8;
    - email removal (commit author and committer). The one recorded exception is the git fallback's two commit objects inside `.prtool/git/` (below; threat model T-PII-2); nothing from them reaches the snapshot with an email.
  - Partition the data per WI-06.
  - Parse the diff (WI-02) as a self-check.
  - Make the command idempotent: skip when the manifest matches; `--force` refetches.
  - Emit OpenTelemetry spans.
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
  - The git-derived diff goes through the same exclusions, scan (WI-07s) and partitioning as a gh diff. The manifest records the method in `diffSource` (WI-06).
- **Depends on:** WI-02, WI-05, WI-06.
- **Acceptance:**
  - (a) The user runs fetch on the 5 benchmark PRs listed in `docs/private/benchmark.md` (the benchmark core; the M0 exit gate, user decision 2026-12-09). Each succeeds, its diff parses, and its file count matches GitHub's. The other candidate PRs listed there are optional for M0. **This run waits for WI-07s to merge** (Faramir, WI-06 advisory A5): until then fetch is exercised only with fake runners and synthetic data, because without rule 5 the title, body and commit messages would keep emails. WI-07 and WI-07s may each merge with (a) outstanding; the user's run is recorded in the WI-17 exit note (section 4), and no WI-07 or WI-07s PR holds it (Elrond, wave-2 P4).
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

### WI-07s-a: Redaction key provider, `.prtool` check, denylist loader and `Redactor` factory (Gimli, Lane B)
- **Purpose:** the first, separately mergeable part of WI-07s (Elrond, wave-2 advisory A3). It depends only on WI-05, WI-R1 and WI-R2, so WI-08 acceptance (`llm ping`) does not wait for WI-06 or WI-07. The redaction spec (§1.6, §2, §3.6) and the threat model (T-PII-4) refer to these deliverables as WI-07s; WI-07s-a is the item that delivers them.
- **Deliverables** (all in `PrTooling.Cli`, the composition root):
  - **Canonical `.prtool` check** (Faramir, wave-2 R4), run before the key or the denylist is read and before any write or egress. `.prtool` is the one under the canonical prtool solution root found by the WI-05 location rule (step 2: walk up from `AppContext.BaseDirectory` to `PrTooling.slnx`; the start directory is an input, and there is no current-directory input), never one under the current directory, `git rev-parse` or an environment variable. When `.prtool` exists, all of these must hold, otherwise the command stops with one actionable line and exit code 2:
    - `realpath(.prtool)` equals `<canonical root>/.prtool`, compared ordinal;
    - `lstat` shows a directory, not a symbolic link;
    - (Unix) it is owned by the current user and is not group- or other-writable.
    When `.prtool` is absent, only the key provider creates it (`mkdir` with mode 0700, never following a link) and then runs the check; a command that only reads the denylist (`llm ping`) creates nothing. Fetch's own `.prtool/` writes (the WI-07 git fallback) come after this check because WI-07s runs it first in fetch; WI-09's cache, audit and debug capture run after it through the composition root.
  - **The file-backed `IRedactionKeyProvider`** (redaction-spec §1.6, §2; threat model T-PII-4). WI-07s (placeholder ids in findings) is its first consumer; WI-09 reuses it.
    - On first use it creates `.prtool/redaction.key` holding 32 bytes from a cryptographic RNG, created with mode 0600 at creation time (no window with wider permissions) and without overwriting an existing file.
    - On later runs it reads and reuses the existing key.
    - It fails closed: if the key file exists but cannot be read, or is not exactly 32 bytes, the command stops with one actionable line and exit code 2. It never regenerates a key silently, because that would change every placeholder id.
    - The key value, any part of it and its length never appear in stdout, stderr, logs, spans, exceptions, findings, the manifest or the cache.
  - **Denylist loader** for `.prtool/denylist.txt` (user routing 2026-12-11, with Faramir's conditions from his WI-R2 review and his wave-2 R1). It reads the file and hands its terms to the factory below (the `CUSTOM_TERM` detector, WI-R2):
    - **Open, not probe:** the loader opens the final component with `O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC`, after the `.prtool` check above. It never decides anything with `File.Exists` or `FileInfo.Exists`, which return false on `EACCES`, `ENOTDIR` and some link cases and would turn a read failure into "no terms".
    - **Missing:** the file is missing only when that open fails with `ENOENT` (which includes an absent `.prtool`). A missing file means zero terms, and the stderr visibility line says so (Faramir approved this rule in his wave-2 review). Every other `errno` (`EACCES`, `ENOTDIR`, `ELOOP`, a dangling link) is exit code 2.
    - **Checks on the opened handle:** the handle must be a regular file (not a FIFO, directory, socket or device), not group- or other-writable (Unix), and its canonical path from the handle must equal `<canonical root>/.prtool/denylist.txt` (RA-4), as `SecureConfigFile` does for `prtool.local.json` (WI-05). `SecureConfigFile` cannot be reused unchanged, because it refuses any path containing `.prtool`; WI-07s-a either factors its handle-based open into a shared helper that keeps the `.prtool` refusal for configuration files (WI-05's tests stay green) or adds its own.
    - **Size limits** (Elrond, wave-2 advisory A1; redaction-spec §3.6 capacity): at most 10,000 non-blank terms, each at most 100 characters after trimming, in a file of at most 8 MiB (read through a bounded read). Exactly 10,000 terms of 100 characters, including 4-byte UTF-8 characters, must load.
    - **Fail closed on any read problem:** a refused open (any `errno` but `ENOENT`), a handle that fails the checks, invalid UTF-8, a file, term count or term over the limits, or a term the `Redactor` refuses (null or line break) stops the command before any write or egress, with one actionable line that names the file and never quotes a term, and exit code 2.
    - The stderr visibility line reports the denylist path, its SHA-256 and the term count (0 when missing), never the terms. WI-09 records the same SHA-256 and count in the egress audit.
  - **`Redactor` factory and one instance:**
    - **The factory takes no terms from its caller** (Faramir, wave-2 R2). Its only input is the `RedactionKey`; it obtains the terms itself from the denylist loader above. No method of the factory has a parameter that can carry terms (no `IEnumerable<string>`, array, list or loader-result type).
    - The Cli composition root builds exactly one `Redactor` per process through the factory, with the file-backed key, and passes that instance to fetch (WI-07s), the WI-08 LLM client and WI-09 (cache, response redaction, debug capture).
    - The single exception for the key is `llm ping`, whose fixed constant prompt uses `RedactionKey.CreateEphemeral()` (WI-08). Its `Redactor` is still built by the same factory, so the loaded terms apply.
    - **No fallback:** if construction with the terms fails (for example a capacity error, which WI-R2 wraps in `RedactionException` with no term text), the command fails closed with exit code 2. It never falls back to a term-less `Redactor`.
  - **Architecture test** (in `PrTooling.Architecture.Tests`; Faramir, wave-2 R3 and A3). It inspects the compiled `src` assemblies, not source text: IL (`newobj`, `call`, `ldtoken`, read with `System.Reflection.Metadata` or an equivalent) or the Roslyn semantic model. Test projects are exempt. It fails when, outside `PrTooling.Redaction`:
    - any code constructs `Redactor` through `Redactor(RedactionKey)` (the term-less constructor; this also catches a target-typed `Redactor r = new(key);`);
    - any code other than the factory constructs `Redactor` through `Redactor(RedactionKey, IEnumerable<string>)`;
    - any type implements `IRedactor` (a pass-through implementation would bypass both the denylist and the E1 scan);
    - any code reflects on `Redactor`'s constructors (`ldtoken Redactor` used with `Activator.CreateInstance`, `Type.GetConstructor(s)` or `ConstructorInfo.Invoke`);
    - any code other than the `llm ping` command calls `RedactionKey.CreateEphemeral()` (an ephemeral key does not leak, but it breaks placeholder-id stability across runs). Until WI-08 adds `llm ping`, no caller is allowed; WI-08 adds its command type to the allowed set in the same PR.
- **Depends on:** WI-05 (solution-root locator and the handle-based open in `SecureConfigFile`), WI-R1 (`IRedactionKeyProvider`, `RedactionKey`, `IRedactor`), WI-R2 (`CUSTOM_TERM` and `new Redactor(key, terms)`).
- **Acceptance:**
  - (a) Key provider tests (temporary directory with a stub `PrTooling.slnx`, macOS and Linux):
    - first use creates `.prtool/` with mode 0700 and `redaction.key` with mode 0600 and 32 bytes;
    - a second run reuses the same key (placeholder ids for the same value are identical across the two runs);
    - an unreadable key file (mode 0000) or a key of the wrong length fails closed: exit code 2, one actionable line, no new key generated;
    - the key bytes, in hex and base64, appear in no stdout, stderr, log, span, exception message, `security-findings.json` or manifest captured during the tests.
  - (b) `.prtool` check (R4), one row per case, each exit code 2 before the key or the denylist is read: `.prtool` is a symbolic link to a directory outside the solution root; `.prtool` is group-writable (0770); `.prtool` is other-writable (0707); `.prtool` is owned by another user (through an injected `lstat` seam). A `.prtool/` under the current directory (a fake checkout) is never used.
  - (c) Denylist loader (synthetic terms only), one row per case (RA-2):
    - a missing file loads with zero terms and the stderr line says so; an absent `.prtool` does the same for `llm ping` and creates nothing;
    - a `.prtool/denylist.txt` planted under the current directory (a fake checkout) is never read;
    - each fail-closed case gives exit code 2, one line naming the file and no term text in any output: a symbolic link; a dangling symbolic link; `.prtool` at mode 0000; a FIFO named `denylist.txt` (the open does not block); a directory named `denylist.txt`; an unreadable file (mode 0000); a group-writable file; an other-writable file; invalid UTF-8; 10,001 terms; a 101-character term; a file over 8 MiB; a line-break term; a construction failure;
    - exactly 10,000 terms of 100 characters load and match.
  - (d) Factory and composition: the composition root registers exactly one `Redactor`, built by the factory (reference equality in a composition test). WI-07s, WI-08 (g) and WI-09 (f) extend the same test to their consumers, so this item does not depend on them.
  - (e) RA-1 rows for the factory and the architecture test, each of which must make the test fail: a factory overload or call that passes explicit (including empty) terms; a call to `new Redactor(key)` outside `PrTooling.Redaction`; a target-typed `Redactor r = new(key);`; a call to the two-argument constructor outside the factory; a class in `PrTooling.Cli` that implements `IRedactor`; `Activator.CreateInstance(typeof(Redactor), key)`; a call to `RedactionKey.CreateEphemeral()` outside `llm ping`. A mutant that fails to build is invalid, not a kill (RA-1).
  - (f) Faramir signs off.

### WI-07s: Fetch-time secret and PII scan, exit code 10 (Gimli, Lane B)
- **Deliverables:**
  - Run the shared `Redactor` (WI-07s-a) in **scan-only** mode (enforcement point E1) over the diff (whether it came from gh or the git fallback), the touched files, the PR body and the commit messages, before or while writing.
  - Print `SECURITY:` lines for every CRITICAL or HIGH finding to stderr, as fetch runs, in the exact redaction-spec §6 format. Removed lines count.
  - Print a summary of MEDIUM, LOW and INFO counts.
  - Write `security-findings.json`.
  - **Email replacement, snapshot field allowlist rule 5 (WI-14 (a); redaction-spec E1):** before writing, replace every EMAIL-detector (§3.6, WI-R2) match with `[[REDACTED:EMAIL:<id>]]` in the author-visible text (`pr.json` title and body, `commits.json` `commit.message`) and in `eval-only/post-review-commits.json` `commit.message`. It reuses this scan's records, so each placeholder id equals its finding's `placeholderId` (§2 HMAC id, from the WI-07s-a key provider). Replacement is within a line, so line numbers in findings hold. This is the one replacement WI-07s makes; everything else stays scan-only, including `diff.patch`, `files/**` and eval-only review and comment bodies.
  - **Side mapping (WI-04 (iii)):** at its boundary, WI-07s maps `PrTooling.Redaction.DiffSide` to Core's `Side` (schema `$defs/side`) explicitly, because Redaction is BCL-only and references no other project (ADR-0001 §4).
  - **Exit code 10** when any CRITICAL or HIGH finding exists. The snapshot is still written.
  - There is no flag that disables scanning.
  - **Fetch wiring:** fetch runs the WI-07s-a `.prtool` check, loads the key and the denylist, and receives the one shared `Redactor` before it writes anything (snapshot files or the `.prtool/git/` fallback repository), so a key, `.prtool` or denylist failure leaves no partial snapshot.
  - **Optional, defence in depth (Faramir, WI-06 advisory A5):** the snapshot writer may also run the §3.8 `FileExclusion.Classify` on each touched file and refuse a file that classifies as excluded but is not in `excludedFiles`.
- **Real PRs (Faramir, WI-06 advisory A5):** no fetch of a real PR writes a snapshot until this item merges, because rule 5 lives here. The user's 5-PR run (WI-07 acceptance (a)) happens after this merges and is recorded in the WI-17 exit note (section 4), not in this item's or WI-07's PR.
- **Depends on:** WI-07, WI-07s-a (key provider, `.prtool` check, denylist loader, shared `Redactor`), WI-R1, WI-R2.
- **Acceptance:**
  - (a) A synthetic snapshot with planted fakes (generated by the factory at runtime) produces the expected findings, line numbers, `diffChange` values and exit code 10. A clean snapshot exits 0.
  - (b) No planted value appears in stderr, stdout, `security-findings.json`, the manifest, logs or spans (a subset of redaction-spec test 38).
  - (c) Real-run findings on the candidate PRs are reported to the user and Faramir immediately (PLAN §8).
  - (d) Fetch fail-closed wiring, one row per case (RA-2): an unreadable key, a `.prtool` that fails the WI-07s-a check (a symbolic link), and a denylist that fails to load (a symbolic link) each stop fetch with exit code 2 and no snapshot directory written.
  - (e) Rule 5: a synthetic PR with an email in the title, the body, a pre-review commit message trailer and a post-review commit message trailer is written with each replaced by `[[REDACTED:EMAIL:<id>]]`, each id equal to the matching finding's `placeholderId`, and the same email in `diff.patch` left raw and reported.
  - (e2) Denylist in fetch (temporary directory with a stub `PrTooling.slnx`, synthetic terms only): a term in the PR body is reported as `CUSTOM_TERM`, and fetch receives the composition root's `Redactor` instance (the WI-07s-a composition test, extended; reference equality).
  - (f) Faramir signs off.

### WI-R1: Redaction engine and types (Galadriel, Lane C)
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
  - Publish the types in the first PR so that WI-08 and WI-06 can build against them.
- **Depends on:** WI-01.
- **Acceptance:** redaction-spec §8 cases 1–6, 8, 9, 14–17, 19, 29–34, 36 and 40 (construction clauses: `RedactedText` declared only in `PrTooling.Redaction`, sealed non-record class, no public, protected or `init` member that sets its text; R3-3) pass (written by Samwise in WI-R3), and Faramir signs off. Cases 8, 9 and 15–17 exercise §3.2 detectors and the §3.7 lockfile allowlist, which this item delivers. Case 35 needs the §3.3/§3.4 detectors and is accepted under WI-R2. Case 37 (fail closed: no HTTP request, cache or debug file) needs the LLM client and cache, so it is accepted under WI-09 (c) only.

### WI-R2: Redaction detectors §3.3–3.6 (Galadriel, Lane C)
- **Deliverables:** the connection-string, keyword-assignment, high-entropy and PII/financial/identifier detectors (Luhn, mod-97, NI prefixes, the `CUSTOM_TERM` denylist passed in as data), plus their allowlists.
  - Every new category is added to `RedactionCategories.All`; the WI-R1 test that enforces this must stay green.
  - If not already wired at merge integration: set `KnownPublicValues.DefaultSha256 = KnownPublicValueHashes.Sha256`, and replace `EngineTests.Built_in_known_public_set_is_empty_until_wi14_delivers_it` with a positive test asserting the built-in set is exactly the four WI-14 hashes (`KnownPublicValues.DefaultSha256.SetEquals(KnownPublicValueHashes.Sha256)`).
  - The §3.7 known-public set (WI-14 (b)) is matched on a detector span's exact value. Confirm that some detector emits a span equal to exactly `devstoreaccount1` and exactly `UseDevelopmentStorage=true`; otherwise those two entries can never fire. Either show the detector and a test, or record which detector change makes them reachable.
- **Depends on:** WI-R1.
- **Acceptance:** redaction-spec §8 cases 7, 10–13, 18, 20–28 and 35 pass; case 28 covers all four §3.7 known-public values, including `devstoreaccount1` and `UseDevelopmentStorage=true` in their usual connection-string context, each kept and recorded as INFO `KNOWN_PUBLIC`; and Faramir signs off.
- **Not in WI-R2:** reading `.prtool/denylist.txt` and passing it to `new Redactor(key, terms)` is WI-07s-a; the §3.1 PEM-context and base64-run rules are WI-R2b.

### WI-R2b: PEM context rule and base64 body-run heuristic (Galadriel, Lane C)
- **Purpose:** closes Faramir's WI-R1 advisory A8 (cases Q3f, Q3k and Q1k in his WI-R1 review), routed here by the user on 2026-12-11. It is not an egress gate, but it must land before the M0 exit check (WI-17).
- **Deliverables** (`PrTooling.Redaction` only, BCL-only, no new dependencies):
  - **PEM BEGIN in the `@@` function context:** a PEM `BEGIN` marker in a hunk header's function context (the text after the closing `@@`) opens a block over **both sides** of that hunk, so every body line of the hunk (context, `-` and `+`) is treated as inside the block (§3.1 categories). git computes the function context from the preimage, so the header cannot say which side the key is on; treating both sides fails closed (Elrond, wave-2 advisory A2). Today only the marker itself is redacted and the body lines leak. git's default function-context rule never selects a line that starts with '-', so the rule must not assume the marker is visible in the hunk body.
  - **Base64 body-run heuristic:** two or more consecutive quoted or bare base64 lines of exactly 64 or 76 characters are redacted (category set by the §3.1 amendment below), even with no visible `BEGIN` (a key body in a non-`.pem` hunk). It backs up the §3.8 exclusion of PEM-like entries.
  - **redaction-spec §3.1 amendment** describing both rules, drafted in this item's PR and approved by Faramir as the spec owner. It also settles the category a base64 body run gets (`PRIVATE_KEY` or `CERTIFICATE_BLOB`, open until then), and retargets the §3.1 out-of-scope residual line that currently reads "`[forward]` WI-R2" to WI-R2b.
  - **`RedactionPolicyVersion` minor bump** (to the next minor version after the one WI-R2 ships), because detection widens.
- **Depends on:** WI-R2. Starts after WI-08 starts (lane order). Acceptance needs the new §8 cases from Samwise (WI-R3, RA-6).
- **Acceptance:**
  - (a) The new redaction-spec §8 cases for both rules, written by Samwise, pass: a `BEGIN` only in the function context with body-only changes (base and head sides each), two or more consecutive 64- and 76-character lines (quoted and bare), and non-matches (a single line, other lengths, non-base64 characters).
  - (b) All existing §8 cases stay green, and property 31 stays green at the current sample counts.
  - (c) RA-1 mutation table for both rules; each side, each line length and quoted/bare has its own row (RA-2).
  - (d) Faramir signs off.

### WI-08: LLM provider, LiteLLM client, LLM startup check (Galadriel, Lane C)
- **Deliverables:**
  - Configuration from the user's Claude Code environment (user decision C; ADR-0001 Q3/Q4), read from prtool's own process environment only. prtool never parses Claude Code's, Copilot's or any other tool's settings files (decision "prtool reads only its own process environment", Gimli 2026-12-09; changing that needs a new decision).
    - **How the values reach prtool:** the user runs prtool from a Claude Code session, which passes its `ANTHROPIC_*` environment on to the commands it starts. `ANTHROPIC_CUSTOM_HEADERS` must **never** be put in a plaintext dotfile (`.zshrc`, `.bashrc`, `.profile`, `.env` or similar). The startup check reports "missing" when prtool is run outside such a session.
    - `ANTHROPIC_BASE_URL`: the gateway base URL.
    - `ANTHROPIC_CUSTOM_HEADERS`: the gateway auth headers. **These values are credentials.** They are parsed into an in-memory, `ToString()`-safe type and sent only on requests to the allowlisted host. They are never logged, cached, captured, put in spans or exception messages, written to disk, or written to `.squad/`. A parse error names the variable but never quotes its content.
    - Model: `ANTHROPIC_MODEL`, otherwise an `ANTHROPIC_DEFAULT_*_MODEL` value (document which tier).
  - **A base URL that must be HTTPS and whose host is on the allowlist.** The allowlist is `llm.allowedHosts` in `prtool.local.json` (loader from WI-05). There is no default in code: a missing or empty list fails closed before any request, and no environment variable extends it. Plain HTTP is allowed only for loopback. TLS validation is never disabled. Redirects to any other host are refused, so the credential headers never leave for a non-allowlisted host. Direct provider hosts are refused unless the user allowlists them (T-CR-4).
  - An `IChatClient` built from the provider adapter that matches the gateway's format (ADR-0001 §5): the `OpenAI` client for an OpenAI-compatible endpoint, otherwise an Anthropic Messages adapter.
  - **The public API accepts only `RedactedText`** for prompt content (redaction-spec E2). There is no `string` overload.
  - **Redactor:** the client receives the one shared `Redactor` instance from the Cli composition root (WI-07s-a), built from the file-backed key and the `.prtool/denylist.txt` terms. It never constructs a `Redactor` itself. `llm ping` is the single exception for the key (below), and its `Redactor` still comes from the WI-07s-a factory, which loads the terms itself.
  - Timeout and retry through `Microsoft.Extensions.Http.Resilience`, with exactly one retry layer (document which).
  - `UseOpenTelemetry()` with sensitive-data capture off, and no headers or bodies in spans.
  - A startup check: base URL present and allowlisted, credential headers present (printed as "present" or "missing" only), and endpoint reachable, with no token spend.
  - `prtool llm ping`: one fixed, source-free prompt (a compile-time constant, wrapped through the redactor). `llm ping` **always** uses a temporary in-memory key: the constant prompt contains no value to identify, no placeholder ids are emitted, and no key file is written. This is the one exception to the file-backed key in redaction-spec §1.6/§2 (user override 2026-12-09, Elrond R3-2). Prints the model, latency and tokens.
  - `.env.example` at the repository root (T-CR-5): it documents the **names** of the environment variables prtool reads (`ANTHROPIC_BASE_URL`, `ANTHROPIC_CUSTOM_HEADERS`, `ANTHROPIC_MODEL`, `ANTHROPIC_DEFAULT_*_MODEL`, `OTEL_EXPORTER_OTLP_ENDPOINT`), one comment line each, with **no values**. There is no `.env` workflow: prtool reads its process environment and never loads a `.env` file.
- **Depends on:** WI-01 and the WI-R1 types to start building (the allowlist and the `Redactor` arrive as options; unit tests may build a test `Redactor`); **acceptance depends on the WI-05 configuration loader** (`llm.allowedHosts`, exit code 2 cases), **on the WI-R1 engine** (tests 39 and `llm ping` need a `RedactedText`, which only the engine constructs; user override 2026-12-09, Elrond R3-2) **and on the WI-07s-a `Redactor` factory** (the shared instance and the denylist, (g) and `llm ping`). It does not wait for WI-06, WI-07 or WI-07s. Q3 and Q4 are closed (user decision C).
- **Acceptance:**
  - (a) Fake-handler tests cover 401, 429 with retry, timeout, an unreachable host, missing `ANTHROPIC_BASE_URL`, missing or malformed `ANTHROPIC_CUSTOM_HEADERS`, an HTTP non-loopback URL, a non-allowlisted host and a redirect to a non-allowlisted host. Each gives a one-line actionable error with no stack trace and no header content.
  - (a2) Through the WI-05 loader, `llm ping` with `llm.allowedHosts` missing, empty, holding an invalid hostname or holding the template placeholder `llm-gateway.example.com` exits with code 2 before any request and names the key. With a file that holds only `llm.allowedHosts` (synthetic `gateway.example.net`) and no `allowedRepositories`, `llm ping` passes the configuration check.
  - (b) The credential canary (redaction-spec test 39) passes.
  - (c) **The user runs `prtool llm ping` once successfully** through the gateway (PLAN §4.5).
  - (d) **Gateway format check:** Galadriel confirms whether the user's gateway (the host in `llm.allowedHosts`) offers an OpenAI-compatible endpoint or needs the Anthropic Messages format, records the answer in `.squad/decisions/inbox`, and the shipped adapter matches it. The check never prints environment variable values.
  - (e) `.env.example` lists every variable prtool reads, and a test asserts that no line in it assigns a non-empty value.
  - (f) Faramir signs off.
  - (g) The WI-07s-a composition test is extended: the LLM client receives the composition root's `Redactor` instance, and `llm ping`'s ephemeral-key `Redactor` is built by the WI-07s-a factory with the loaded terms. A synthetic denylist term in a prompt is redacted as `CUSTOM_TERM` before the fake handler sees the request. The `llm ping` command type is added as the only allowed caller of `RedactionKey.CreateEphemeral()` in the WI-07s-a architecture test, which stays green.

### WI-09: Cache, cost, egress audit, response redaction, debug capture (Galadriel, Lane C)
- **Deliverables:**
  - **Cache:** a `DelegatingChatClient` under `.prtool/cache/llm/`.
    - The key is SHA-256 over canonical JSON of `{ promptVersion, redactionPolicyVersion, model, redacted messages, output-affecting options }` (T-EG-4).
    - `promptVersion` is required for cacheable calls. Without it the call bypasses the cache and logs a warning.
    - Supports `--no-cache` and `--refresh-cache`.
  - **Response handling (E3):** redact the response, then log any findings as category and count only.
  - **Cost:** tokens from `Usage`. Cost comes from the gateway's per-response cost header if it returns one (Galadriel checks this in this item), otherwise from a local price table. Emitted as a log line and as metrics.
  - **No request headers** are written to the cache, debug captures or the egress audit; in particular no `ANTHROPIC_CUSTOM_HEADERS` value.
  - **Budget:** a per-run token and cost cap that aborts the run.
  - **Egress audit (T-EG-3):** append to `.prtool/audit/egress.jsonl`, with no content. Each record holds:
    - timestamp, run id, PR ref;
    - prompt version and redaction policy version;
    - SHA-256 of the redacted payload;
    - redaction counts by category;
    - the snapshot partitions used, which must be `author-visible` only on the authoring path;
    - model, tokens and cost;
    - SHA-256 of the `prtool.local.json` in effect (threat model T-CR-8);
    - SHA-256 of `.prtool/denylist.txt` and its term count, both from the WI-07s-a loader (count 0 and no hash when the file is missing), so a run without the denylist is visible afterwards (Faramir, wave-2 A2).
  - **Debug capture:** opt-in with `--capture`, written to `.prtool/debug/<run-id>/`. The writer accepts only `RedactedText` (E4). Of each `RedactionRecord` it persists only the line-level fields `{ path, side, line, category, severity, detectorId, placeholderId }`; `startCol` and `endCol` are engine-internal and are never written (redaction-spec §7 as amended on the WI-R2 branch; user decision 2026-12-11; Elrond, wave-2 P2).
  - **Redaction key:** uses the file-backed `IRedactionKeyProvider` delivered by WI-07s-a; it does not create its own.
  - **Redactor:** response redaction, the cache key's redacted messages and debug capture use the one shared `Redactor` instance from the Cli composition root (WI-07s-a), so the `.prtool/denylist.txt` terms apply. WI-09 never constructs a `Redactor`.
- **Depends on:** WI-08, WI-R2, WI-07s-a (key provider, the shared `Redactor`, the denylist loader's SHA-256 and count), WI-07s (the fetch-scan pipeline used by test 38).
- **Acceptance:**
  - (a) A repeated request gives a cache hit.
  - (b) Changing the prompt version, redaction policy version or model misses the cache.
  - (c) An injected redactor fault means no request is sent and no file is written (redaction-spec test 37).
  - (d) The end-to-end canary (redaction-spec test 38) passes, using the WI-07s pipeline.
  - (e) Faramir signs off.
  - (f) The WI-07s-a composition test is extended: the cache, response redaction and debug capture receive the same `Redactor` instance as fetch, and a synthetic denylist term in a response is redacted as `CUSTOM_TERM`.
  - (g) Debug capture is line-only: after a `--capture` run with at least one redaction (synthetic input), no JSON key in any file under `.prtool/debug/<run-id>/` matches `*col*` (case-insensitive), and each persisted record has exactly the seven line-level fields.
  - (h) The egress audit record carries the denylist SHA-256 and term count; a run with no denylist records count 0.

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

### WI-R3: Redaction test suite (Samwise, Lane D)
- **Deliverables:** redaction-spec §8 cases 1–37 and the architecture test 40, in `PrTooling.Redaction.Tests` and `PrTooling.Architecture.Tests`, using the seeded `FakeSecretFactory` (no secret-shaped literals in source). Case 37 and canary test 38 are accepted under WI-09, and canary test 39 under WI-08, but Samwise writes them here. Samwise also writes the §8 cases that WI-R2b's §3.1 amendment adds (PEM `BEGIN` in the `@@` function context, base64 body runs); WI-R2b's acceptance needs them (RA-6).
- **Depends on:** WI-01. Writing can start on day 1 against the published WI-R1 API. For the WI-R2b cases: WI-R2b's redaction-spec §3.1 amendment, approved by Faramir (Elrond, wave-2 P3).
- **Acceptance:** the suite runs in CI; the gitleaks scan (WI-01, ADR-0001 §8) reports nothing on the repository, both in CI and through the local script, with the suite committed; seeds are printed on failure. (GitHub push protection is added once the GitHub remote exists; it is not an M0 criterion.)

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
- **Already delivered:** `docs/security/threat-model.md` and `docs/security/redaction-spec.md`, which cover the redaction rules, secret-scan rules, egress allowlist, retention and the T-CR-5 ruling.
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
- **Scope:** the PRs for WI-01 (gitleaks choice and configuration, CODEOWNERS, fixtures path check), WI-05, WI-06, WI-07 (including the two-commit git fallback), WI-07s-a (the redaction key provider, the `.prtool` check, the denylist loader, the `Redactor` factory and its architecture test), WI-07s, WI-R1, WI-R2, WI-R2b, WI-08 and WI-09.
- **Acceptance:** an explicit approve or reject on each, citing the threat-model or redaction-spec rule.

### WI-16: Review gate (Elrond)
- **Scope:** every M0 PR. The checklist is the threat model's per-PR checklist plus:
  - no secret-shaped literals;
  - nothing committed under `fixtures/` except `fixtures/synthetic/`;
  - architecture tests never weakened;
  - no INV case deleted or loosened without a schema README change approved by Gandalf;
  - no path from eval-only types to anything author-facing;
  - lock files updated together with `Directory.Packages.props`;
  - CI green.
- **Acceptance:** each PR has a verdict that references the checklist.

### WI-17: M0 exit check (Gandalf)
- **Deliverables:** an exit note appended to this file mapping each §4.5 criterion to its evidence. The note records the user's 5-PR benchmark fetch run (WI-07 acceptance (a), run after WI-07s merges): for each PR, success, diff parsed, file count matching GitHub, `diffSource` method and exit code (0 or 10), matching the section 4 row. The evidence contains no private content: it names no benchmark repository, PR number or title, or internal host (it refers to "the 5 benchmark PRs listed in `docs/private/benchmark.md`").
- **Depends on:** everything above.

## 4. Mapping to PLAN §4.5 exit criteria

| §4.5 criterion | Satisfied by | Evidence |
|---|---|---|
| `prtool fetch` works on the benchmark-core PRs (user decision 2026-12-09: the 5 benchmark PRs listed in `docs/private/benchmark.md`; the other candidates are optional for M0) | WI-05, WI-06, WI-07, WI-07s-a, WI-07s | 5/5 core snapshots from the user's run after WI-07s merges, recorded in the WI-17 exit note; file counts match GitHub; `diffSource` recorded (gh or git fallback); findings reported (exit 0 or 10, both count as success) |
| every diff line maps to a `Change` | WI-02, WI-04, WI-04b, WI-12 | baseline story valid (INV-COV-1/2) for every snapshot |
| `PrStory` schema validates | schemas, WI-03, WI-04, WI-10, WI-11 | examples valid; P5; all INV cases green |
| unit tests green | WI-01 CI and all test items | CI on `main` |
| one end-to-end LLM call with the user's LiteLLM auth | WI-08 (with WI-R1 and the WI-07s-a factory) | user-run `prtool llm ping` through the user's approved gateway (host from `llm.allowedHosts` in `prtool.local.json`) using the Claude Code `ANTHROPIC_*` configuration (output: model, tokens, latency; no header values) |
| (§4.3) startup checks, clear errors | WI-05, WI-08 | fake tests; a manual run with gh logged out |
| (§4.3) prompt/response capture with secret redaction | WI-R1, WI-R2, WI-R2b, WI-07s-a (shared `Redactor`, denylist), WI-07s, WI-08, WI-09, WI-R3 | redaction-spec tests 1–40 green, including the canaries |

## 5. Risks

- **Gimli is the bottleneck.** Gimli's Lane B (WI-06, WI-07, WI-07s) is the critical path to the exit gate. Mitigations:
  - WI-03 moved to Legolas (user decision, 2026-12-09), and WI-04a, WI-04 and WI-04b moved to Legolas (user decision, 2026-12-11), so Gimli has one open lane;
  - Samwise's WI-10 data de-risks WI-04.
- **Cross-lane hand-off:** WI-04 needs WI-03 (done) and WI-04a first; WI-04's `--snapshot` wiring needs the WI-06 reader interface, which Gimli commits first. WI-08 and WI-09 (Galadriel) need WI-07s-a (Gimli) for the shared `Redactor` with the denylist and the redaction key provider, and WI-09 also needs WI-07s for the fetch-scan pipeline. WI-07s-a depends only on WI-05, WI-R1 and WI-R2, so the `llm ping` exit criterion does not wait for WI-06 or WI-07 (critical path in section 2).
- **Galadriel's lane is serial** (R1, R2, 08, R2b, 09). WI-08 only needs the R1 *types* to start, and starts once WI-R2 is in review. WI-R2b must merge before WI-17.
- **Real-PR fetch waits for WI-07s:** WI-07 acceptance (a) cannot run until rule 5 (WI-07s) merges (Faramir, WI-06 advisory A5). The run is recorded in the WI-17 exit note.
- **Gateway format unknown:** whether the gateway is OpenAI-compatible or needs the Anthropic Messages format is confirmed in WI-08 (d). The adapter is isolated behind `IChatClient`, so either answer only changes the adapter.
- **Large diffs:** GitHub may truncate them (expected for the largest benchmark PRs). The read-only git fallback in WI-07 handles this; the manifest records the method.
- **Missing local configuration:** every command that needs an allowlist fails closed until the user creates `prtool.local.json` from `prtool.example.json` in the prtool solution root, or passes `--config` (WI-05). This is deliberate: the code ships no defaults.
- **Bugbot delimiters** are not yet known. Stripping fails closed.
- **Real secrets found at fetch:** this is an incident path, not a tooling one (redaction-spec §6.6).
- **The HunkRef depends on the generator.** That is acceptable for experiments (Q-M0-4).

## 6. Open questions specific to M0

- Q-M0-1: Closed (user, 2026-12-09). The exit gate is the benchmark core of 5, listed in `docs/private/benchmark.md`. The other candidates are optional for M0. This matches Faramir's data-minimisation commitment (threat model §1.1: "benchmark core first").
- Q-M0-2: May artefacts derived from private PRs ever be committed? The plan assumes no.
- Q-M0-3: Closed. The post-review partition rule is decided in WI-06 and Faramir has confirmed it (`.squad/decisions.md`). The "at or after `T`, compared as UTC instants" amendment is recorded in `.squad/decisions`.
- Q-M0-4: What is the canonical diff recipe for real authoring agents? Deferred to the M1 ADR on where `PrStory` lives (PLAN §11.2).
- Q-M0-5 (T-EV-3, M1): for PRs with long review histories (the long-history benchmark PR), should the retro-author work against the diff at the last commit before the first review? This needs a second snapshot diff. Deferred to M1, but WI-06 records `firstReviewAt` so it stays possible.

## 7. Deferred (explicitly not M0)

- Retro-author prompts and the Authoring project.
  - **Forward note for M1 Authoring (O-1, owner Galadriel):** the authoring prompt builder has a single switch that controls whether the PR body and commit messages are sent. It stays in the code and is **on by default**, so they are sent (after redaction, E2) under the user's O-1 approval; turning it off omits them. M1 acceptance: one test per switch state, and the egress audit records the state.
  - **Forward note for M1 Authoring (T-EG-1, owner Galadriel):** the author-visible prompt builder. It takes only `IAuthorVisibleSnapshotReader` input, sends only author-visible content after redaction, and chunks oversize PRs hierarchically (Exp 1) instead of sending them whole. M0 has no prompt builder; the M0 parts of T-EG-1 are the per-run cap (WI-09) and the partition record in the egress audit (WI-09).
  - **Forward note for M1 Authoring (T-EG-1, owner Galadriel):** a per-request token cap, enforced before the request is sent; a request over the cap is refused, not truncated. M0 has only the per-run cap (WI-09).
  - **Forward note for M1 Authoring (T-PI-4, owner Galadriel):** untrusted PR content is wrapped in per-request random fences, and the system prompt states that fenced content is data. The M0 part of T-PI-4 is Bugbot stripping (WI-06).
- Scoring, split per ADR-0001 §4 (user approval O-4):
  - `PrTooling.Scoring`: deterministic scoring. The primary metric. It does not reference `Llm`.
  - `PrTooling.Scoring.Judge`: an LLM judge that interprets human reviewer comments. It may reference `Llm` and `Store.Evaluation`, is never referenced by `Authoring` or `Web.Api`, and sends only `RedactedText`. Its scores are reported separately from the deterministic score and labelled as LLM-judge scores.
- Heuristics classifier; Analysis and Roslyn.
- Web.Api and both viewers (M1; ADR-0002 comparison criteria; loopback binding and CSP per Faramir).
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
- Re-review A7: the note on how `ANTHROPIC_*` reaches prtool, and never putting `ANTHROPIC_CUSTOM_HEADERS` in a plaintext dotfile (WI-08, ADR-0001 Q3).

**Deferred, from the first review:**

- Give `author-visible/` its own `prRef` and policy version, so the author path never reads the root `manifest.json`.
- Move eval-only snapshot writing out of `PrTooling.Store` (into `Store.Evaluation` or `Cli`).
- Add a DI test that the authoring command path never resolves `IEvaluationSnapshotReader`.
- Add "PR body edited after review stays author-visible (flag only)" as an explicit T-EV-2 residual.
- Define how a bare-diff validator run (no snapshot) reports that INV-DIFF-3 was not checked.
- Consider making `model` required for `producer.kind` `"author"`.
- Decide on a pre-commit hook for `fixtures/raw/` paths. (The CI check is now adopted in WI-01 via RR3.)

**Deferred, from the re-review (A1 residuals):**

- `.squad/decisions.md` still says "after T" for the post-review rule until Bilbo's ">=" inbox decision is merged by the Scribe.
- Resolved 2026-12-10 (WI-00): the tracked `docs/PLAN.md` §4.4 now shows `fixtures/raw/<owner>/<repo>/<n>/`. The user's private original in `docs/private/PLAN.md` is unchanged.
- CODEOWNERS owner names are pending from the user (placeholder in WI-01).
