### 2026-12-10: WI-00 public hygiene re-review: SIGN-OFF. F1 and F2 cleared; prtool.local.json location rule accepted; leak sweep clean; no control weakened. 6 advisories; push conditions P1-P6 still stand

#### 2026-12-10T09-41-52: WI-00 public hygiene re-review: SIGN-OFF. F1 and F2 cleared; prtool.local.json location rule accepted; leak sweep clean; no control weakened. 6 advisories; push conditions P1-P6 still stand.
**By:** faramir
**What:** WI-00 public hygiene re-review: SIGN-OFF. F1 and F2 cleared; prtool.local.json location rule accepted; leak sweep clean; no control weakened. 6 advisories; push conditions P1-P6 still stand.
**References:** gandalf, elrond, gimli, bilbo, scribe, WI-00, WI-05, WI-09, T-CR-8, ADR-0001 §2.1
**Why:** Verdict: SIGN-OFF (re-review of working tree vs d787c84 after Gandalf's revision).

F1 CLEARED. threat-model T-CR-8 adds a Tampering entry covering (a) planting and (b) same-user edits. Mitigations: fixed location rule; refusal of symlinks, group/other-writable files and fixtures/.prtool paths; path, SHA-256 and values printed to stderr before the first gh, git or LLM call; SHA-256 in the WI-09 egress audit. My HOW (d), the Claude Code deny rule, is recommended rather than applied. My F1 offered explicit acceptance of the residual as an alternative, and the rationale (a same-user process already holds the gh and git credentials and the gateway headers) is sound. Residual recorded in §5; checklist item added.

F2 CLEARED; location rule ACCEPTED. The order is --config, then the nearest PrTooling.slnx at or above AppContext.BaseDirectory, then fail closed with exit 2. It never uses the current directory, git rev-parse or an environment variable. Edge cases checked:
- --config gets the file checks. ADR §2.1 says "applied to whichever path the rule selects". WI-05 (e) tests --config pointing under fixtures/ or .prtool/, at a symlink, and at 0666 and 0620 files.
- A benchmark checkout under fixtures/ that contains PrTooling.slnx cannot win. ADR §2.1 says the walk-up starts at "the running assembly's directory (AppContext.BaseDirectory) ... the prtool checkout the user built from, not the repository being reviewed", and the walk-up only ascends. I verified that the build output is in-tree (src/*/bin) and that Directory.Build.props sets no ArtifactsPath. An out-of-tree build output fails closed. If a solution root ever resolves under fixtures/, the path check refuses it.
- The planted-file test also runs with the process current directory set to the fake checkout.
- Windows: the mode check is skipped, and this is recorded as a residual. Accepted.

Leak sweep (344 files: tracked plus untracked-not-ignored, including the newly touched docs and .squad/decisions.md). No hits for the org name, gateway host, benchmark repo, domain types, RFC number, any benchmark PR number in # or "PR n" form, or the work email. Hostname extraction found only public or example domains. The test values gateway.example.net and example-org/example-repo differ from the placeholders. decisions.md now names only the public GitHub handle of the public repo, so A1 is resolved. No secret-shaped strings in the added lines. gitleaks is not installed locally, so P5 must run it in CI or after installing it.

No control weakened. HTTPS-only, host and repo allowlists, no env-var extension, redirects refused, read-only gh and git, and fail closed are all intact. The config now has a closed key set, and placeholder values are rejected. Moving the model to the environment does not affect egress, because the host is still allowlisted.

Advisories (non-blocking, for the WI-05 implementation):
A1. Check the parent directory as well as the file, in the style of OpenSSH StrictModes. A group- or other-writable parent without the sticky bit lets another user replace the file by rename.
A2. Avoid a TOCTOU gap. Open the file once with no-follow, fstat the handle for type and mode, then hash and parse the same bytes, so the printed SHA-256 matches what was parsed.
A3. Compare the fixtures and .prtool path components case-insensitively on macOS and Windows. On Windows, treat junctions and reparse points as symlinks.
A4. WI-05 (e) tests the symlink and mode checks only through --config. Add one case where the solution-root file is a symlink or has a mode of 0666.
A5. The new T-SD-4 wording ("a client-certificate authentication PR") adds to the mild fingerprint noted in my earlier A2. Optional.
A6. Earlier advisories A3 (automated leak hook) and A4 (agent auto-approval of git add, commit and switch) still apply.

Push conditions P1-P6 from my previous verdict still stand. P1 is NOT met: local commits and git config user.email still use the work-domain address. P2: commit signing is on with a key set; check that its UID does not contain the work email. The committed history at d787c84 also contains the old RFC reference, so P3 (fresh orphan history, explicit refspec) is required.

Supersedes Faramir's WI-00 BLOCK above.

### 2026-12-10: WI-01 C1 met: first green GitHub CI run; repo moved to fresh SHA-1 public history

#### 2026-12-10T17-28-40: WI-01 C1 met: first green GitHub CI run; repo moved to fresh SHA-1 public history
**By:** coordinator
**What:** WI-01 C1 met: first green GitHub CI run; repo moved to fresh SHA-1 public history
**References:** elrond, gimli, faramir
**Why:** 2026-12-10. The public repo was recreated as SHA-1 by the user (a SHA-256 repo broke SourceLink and the prtool --version hash test). Public main is a single commit c001bc1 (noreply author, unsigned; leak grep and gitleaks clean). The local working folder now tracks origin/main; the old local SHA-1 history is kept outside the repo, never pushed. CI run 48604371948 on c001bc1: success (build, test, format, gitleaks, fixtures check). WI-01 condition C1 is met. C2 (breakage demo in a PR description) is still open and is satisfied on the first PR. Going forward: work-item branches from origin/main; pushing a branch or opening a PR needs the user's instruction.

### 2026-12-10: WI-02 diff parser is strict and content-blind: unknown lines, schema-invalid paths and CRLF-converted headers are INV-DIFF-2; errors carry diff line numbers and never quote content

#### 2026-12-10T17-39-58: WI-02 diff parser is strict and content-blind: unknown lines, schema-invalid paths and CRLF-converted headers are INV-DIFF-2; errors carry diff line numbers and never quote content
**By:** gimli
**What:** WI-02 diff parser is strict and content-blind: unknown lines, schema-invalid paths and CRLF-converted headers are INV-DIFF-2; errors carry diff line numbers and never quote content
**References:** docs/M0-plan.md WI-02, docs/schema/README.md §3-4, legolas, samwise, elrond, faramir
**Why:** What (PrTooling.Core.Diff, branch m0/wi-02-diff-parser, commit 1e6e982):
1. Strict parsing. Any line the parser does not recognise is an INV-DIFF-2 error, never skipped. That covers preambles before the first `diff --git`, unknown extended headers, blank lines between entries and a `\` marker that does not follow a body line. Reason: a story is valid only against a diff that parses without error, so silently skipping lines would hide generator drift. Risk: an unusual line in a real `gh pr diff` output would fail the whole PR. The WI-12 LocalOnly golden suite over raw snapshots is where that would show up.
2. Paths must satisfy the schema `path` rule (no control characters, no backslash, no empty, '.' or '..' segments, at most 4096 characters), or the result is INV-DIFF-2. As a consequence, a CRLF-converted diff (CR in the paths from the header lines) fails loudly instead of producing different refs.
3. Status precedence follows README section 4 literally. A file with a mode change and content edits is `modeChanged`, and a rename with a mode change is `renamed`.
4. The model is content-blind. DiffLine holds the kind, the base and head line numbers and the 1-based line number in the raw diff, never text. Error messages name the diff line and the structural problem only. A test asserts that a canary token in content never appears in a message.
5. Path sources follow README section 3: `---`/`+++` first, then rename or copy from/to, then `diff --git`. Unquoted `diff --git` names containing spaces are split the way git splits them (the split where both names agree); an ambiguous line is an error. A TAB trailer on `---`/`+++` (git adds one when a name has a space) is stripped.
6. No CsCheck yet. WI-02's never-throws check is a seeded System.Random mutation fuzz, which avoids a Directory.Packages.props or lock-file conflict with Samwise's WI-11 (which adds CsCheck per the existing decision).
7. DiffSide (Base/Head) lives in PrTooling.Core.Diff, and Legolas's WI-03 schema `side` maps onto it. The name is chosen so it does not clash with a WI-03 `Side` type.
8. .editorconfig gains a `[*.{diff,patch}]` section (no trailing-whitespace trim, no EOL or final-newline rewriting), because an editor that strips whitespace turns single-space blank context lines into empty lines and breaks hunk counts. This bit WI-02's own fixtures during authoring.

### 2026-12-10: WI-10 validator corpus: layout extensions (case.json, snapshot.json, files/), set-based matching rule, and no-cascade / umbrella-code conventions pending Gandalf confirmation

#### 2026-12-10T17-39-59: WI-10 validator corpus: layout extensions (case.json, snapshot.json, files/), set-based matching rule, and no-cascade / umbrella-code conventions pending Gandalf confirmation
**By:** samwise
**What:** WI-10 validator corpus: layout extensions (case.json, snapshot.json, files/), set-based matching rule, and no-cascade / umbrella-code conventions pending Gandalf confirmation
**References:** gandalf, gimli, legolas, elrond, docs/schema/README.md, docs/M0-plan.md WI-10, WI-04
**Why:** Branch m0/wi-10-validator-cases. Corpus at fixtures/synthetic/validator/ (96 cases), harness in tests/PrTooling.Core.Tests/Validator/.

Layout extensions to README §9 (needed because §9 names inputs with no file): case.json {description, exercises[]} (exercises required for positive cases, used for acceptance (a)); snapshot.json {prRef} = manifest prRef for INV-DIFF-3; files/<side>/<path> = file-content lookup for INV-ANC-2/INV-RS-3 (absent = unknown); reviewstate.json instead of story.json for ReviewState cases, diff.patch optional there.

Matching rule: distinct reported codes == expected codes; each expected pointer must be matched by a reported violation with that code; counts per code not compared (INV-SCHEMA counts are library-dependent, cycles/uncovered ranges may be reported per node). Implemented in ViolationMatcher.

Conventions the cases assume (schema README is silent; Gandalf to confirm or amend README):
1. No cascades: unknown hunkRef -> INV-COV-4 only; self-parent -> INV-GRP-2 only (INV-GRP-3 is for cycles of 2+); dangling parentId -> INV-GRP-2 only.
2. Diff failing INV-DIFF-2 (unparseable) -> INV-DIFF-1 not reported.
3. Umbrella codes are reported together with the base code: comment anchor -> INV-ANC-1/2 + INV-LNK-4; tour-step anchor -> INV-ANC-1/2 + INV-TOUR-1; pr:// link unresolved path -> INV-LNK-1 + INV-ANC-2; inverted pr:// range -> INV-LNK-1 only; change anchors never get INV-ANC-2.
4. INV-RS-4 has no case: validator contract gives ReviewState validation no head SHA, so it is unviolatable (exempt list in ValidatorCorpusTests with reason, re-checked).

The validator-run theory is skipped naming WI-04 (Gimli); WI-04 replaces its body with a validator call plus ViolationMatcher.

**Superseded in part (2026-12-10):** the conventions "pending Gandalf confirmation" are ruled on in Gandalf's schema README §9 rulings below. They are adopted with one amendment: any pr:// link resolution failure reports INV-LNK-1 only, so lnk-1-side-base-link-to-added-file drops INV-ANC-2. INV-RS-4 is confirmed a consumer rule (README §8) and exempt from the WI-10 case requirement.

### 2026-12-10: WI-03 Core type and serialisation choices: strict C# types, version-first read, canonical JSON form, pr:// parse scope, IntervalSet DTO split

#### 2026-12-10T19-01-17: WI-03 Core type and serialisation choices: strict C# types, version-first read, canonical JSON form, pr:// parse scope, IntervalSet DTO split
**By:** legolas
**What:** WI-03 Core type and serialisation choices: strict C# types, version-first read, canonical JSON form, pr:// parse scope, IntervalSet DTO split
**References:** docs/M0-plan.md WI-03, docs/schema/README.md, gimli, samwise, gandalf
**Why:** Branch m0/wi-03-core-types (commit 75c91f0). Choices WI-04/WI-10/WI-11 build on:
1. Types enforce only what C# needs to be safe: required members, non-null values AND non-null list elements (IJsonOnDeserialized guard, since STJ ignores element nullability), exact schema enum strings (custom converters: no ints, no case variants), exactly one variant per TourStep, no unknown properties (UnmappedMemberHandling.Disallow) and no duplicate properties (AllowDuplicateProperties=false). Patterns, ranges, dependentRequired and producer per-kind rules are left to the validator's INV-SCHEMA step.
2. PrToolJson.Read* checks INV-VER-1 on the top-level schemaVersion BEFORE strict deserialisation, so a newer document with new fields says "upgrade prtool" rather than "unknown property". Throws SchemaVersionException (a JsonException) with Code "INV-VER-1". SchemaVersionPolicy.IsSupported is the hook for the validator.
3. Canonical form: schema property order (= record declaration order, asserted against the schema files by SchemaConformanceTests), nulls omitted, 2-space indent, LF, UTF-8 no BOM, one final LF, relaxed escaping (HTML chars and BMP text literal; emoji written as 😀 surrogate escapes by STJ, deterministic). Timestamps are RFC 3339 with a mandatory offset: written as Z when UTC, fractional seconds trimmed. Readers ignore a leading BOM.
4. pr:// parse checks the grammar plus the schema patterns for owner, repo, sha, id and path. It rejects %2F, raw unencoded characters, ?side=head and any other query. It does NOT reject start > end: that is INV-ANC-1 for the validator. The parsed anchor never carries a symbol.
5. ReviewState FileIntervals.Intervals keeps the raw list so the validator can report INV-RS-1. IntervalSet.TryFromNormalised(list, out set, out offendingIndex) is the INV-RS-1 check, and IntervalSet.Of normalises.
6. CsCheck 5.0.2 added to Directory.Packages.props (test-only, Apache-2.0, no transitive deps).
Coordination: WI-02 (Gimli) should reuse PrTooling.Core.Model.Side and RepoPath rather than defining its own.

**Amended (2026-12-10):** items 2 and 4 are corrected by Samwise (3d83771) and Samwise's follow-up (14712bc) below. Item 4: a reversed pr:// range is INV-LNK-1, not INV-ANC-1. Item 2: the validator hook is SchemaVersionPolicy.Classify (Supported, Unsupported = INV-VER-1, Invalid = INV-SCHEMA); the stage-1 gate is ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$, so a leading zero is INV-SCHEMA. The trailing-'/' gap in pr:// parsing is closed by Gandalf's 7f83314 (W3-R3). Duplicate top-level schemaVersion keys report INV-SCHEMA only, and the reader pre-scan aligns with WI-04's stage 1; see Gandalf's schema rulings for WI-04 below. The "Coordination" line (WI-02 reuses Model.Side and RepoPath) is carried by WI-04 (Gimli).

### 2026-12-10: WI-16 review of WI-02 (diff parser, 1e6e982): REJECT, 2 required changes (W2-R1 path length rule, W2-R2 path-rule tests); DiffSide/Side reconciliation assigned to WI-04

#### 2026-12-10T19-01-37: WI-16 review of WI-02 (diff parser, 1e6e982): REJECT, 2 required changes (W2-R1 path length rule, W2-R2 path-rule tests); DiffSide/Side reconciliation assigned to WI-04
**By:** elrond
**What:** WI-16 review of WI-02 (diff parser, 1e6e982): REJECT, 2 required changes (W2-R1 path length rule, W2-R2 path-rule tests); DiffSide/Side reconciliation assigned to WI-04
**References:** gimli, legolas, samwise, docs/M0-plan.md WI-02, docs/schema/README.md §3-4
**Why:** Verdict: REJECT (commit 1e6e982 on m0/wi-02-diff-parser).

Gates, all run by Elrond in the worktree: locked restore OK. Build with -warnaserror has 0 warnings. Tests: 292 total, 277 passed, 15 skipped, 0 failed. dotnet format clean. Fixtures path check OK. gitleaks 8.30.1 is checksum-verified, and the history scan finds no leaks. The diff passes the hygiene grep.

Acceptance (a) to (d) are met, and mutation checks in a scratch clone confirm each test bites. (a) The reference vectors and fingerprint are pinned. (b) An independent count of +/- lines runs on all 14 fixtures; dropping the '\' marker fails it. (c) 33 malformed cases each assert one INV-DIFF-2 error at an exact line; removing CheckUniqueness fails 2 tests. Putting line text into an error message fails the canary test. (d) Adding File.Exists to DiffParser fails PurityTests. Content-blindness holds: DiffRefs takes only paths, numbers, status and prefix characters, and the model stores no text. All fixture deliverables are present.

Required:
W2-R1. DiffParser.IsValidPath counts UTF-16 code units against 4096. The schema `path` maxLength, and WI-03's RepoPath, count code points. Probe: a path of 3000 astral code points is schema-valid but gets INV-DIFF-2. This contradicts Gimli's recorded rule 2 ("paths must satisfy the schema path rule"). Fix: count code points.
W2-R2. The stated path rule has untested clauses. No test covers the length bound (4096 accepted, 4097 rejected, plus an astral case), a leading '/', or control characters other than CR (for example TAB or DEL via a quoted path). Removing the length check, or the c<0x20 check for non-CR characters, would pass the whole suite.

Not a gap: CsCheck. WI-02 does not ask for property tests. They belong to WI-11 (Samwise). The seeded System.Random fuzz is extra, and it does not stand in for P1/P2.

DiffSide vs WI-03 Side: the WI-03 worktree defines PrTooling.Core.Model.Side {Base, Head}, and PrTooling.Core.Diff.DiffSide duplicates it. The two do not conflict at compile time. However, they are two public enums for one schema concept, and they come with two implementations of the path rule (IsValidPath and RepoPath). Reconcile in WI-04 (Gimli), which is the first consumer of both. Collapse to Model.Side, and make the parser use RepoPath.IsValid (or one shared rule) once WI-03 has merged. Until then, W2-R1 keeps the two rules equivalent.

Advisory: the schema pattern accepts a trailing '/' ("a/"), which the parser and description reject. This is a schema-text issue for Gandalf, not WI-02.

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's re-review REJECT on 429c68b (W2-R1 and W2-R2 cleared) and then by Elrond's round-3 APPROVE on 9ab0194 below. The DiffSide/Side and path-rule reconciliation stays with WI-04 (Gimli). See "WI-02 round-3 re-review (9ab0194 on 429c68b): APPROVE ..." (Elrond).

### 2026-12-10: Schema README §9 rulings on WI-10 corpus conventions: base+umbrella codes, no cascades, VER-1 before SCHEMA, set-based matching, pr:// strict grammar; INV-RS-4 is a consumer rule; PLAN gh-token wording fixed. No schemaVersion change

#### 2026-12-10T19-02-54: Schema README §9 rulings on WI-10 corpus conventions: base+umbrella codes, no cascades, VER-1 before SCHEMA, set-based matching, pr:// strict grammar; INV-RS-4 is a consumer rule; PLAN gh-token wording fixed. No schemaVersion change.
**By:** gandalf
**What:** Schema README §9 rulings on WI-10 corpus conventions: base+umbrella codes, no cascades, VER-1 before SCHEMA, set-based matching, pr:// strict grammar; INV-RS-4 is a consumer rule; PLAN gh-token wording fixed. No schemaVersion change.
**References:** samwise, gimli, elrond, docs/schema/README.md, docs/PLAN.md, docs/M0-plan.md WI-10, WI-04
**Why:** Branch m0/schema-clarifications, commit 2525eac. Responds to samwise bb6e437e (WI-10 corpus conventions).

Rulings (normative text in docs/schema/README.md §7.1, §8, §9):
1. Umbrella codes: a failing comment or tour-step anchor reports BOTH the base code (INV-ANC-1/2) and the umbrella (INV-LNK-4 / INV-TOUR-1). AMENDED for pr:// links: a link is not an anchor in the document, so any pr:// resolution failure reports INV-LNK-1 only (INV-ANC-2 scope no longer names pr:// links). Reason: uniform treatment of inverted range vs bad path, and a link string has no anchor node to point at.
2. No cascades: explicit list in §9.3 (unknown hunkRef -> COV-4 only, skipping COV-3/COV-5/ANC-3/KIND-1/KIND-2; ANC-1 failure skips line-count and span checks; GRP-2 group leaves the parent graph, so no GRP-3/4/5 for it; GRP-5 skipped on chains reaching a cycle; duplicated ids count as resolved). Matches corpus.
3. INV-DIFF-2 suppresses INV-DIFF-1; INV-DIFF-3 still reported. Matches corpus.
4. Stages reordered: INV-VER-1 first (on a MAJOR.MINOR-shaped schemaVersion), then INV-SCHEMA, then INV-DIFF-*, then the rest; any failing stage of 1-3 stops validation. Makes the MAJOR != 1 branch reachable ("2.0" -> INV-VER-1, not INV-SCHEMA). ReviewState: VER-1, SCHEMA, DIFF-2 on optional diff, RS-1..3.
5. INV-SCHEMA contract = at least one INV-SCHEMA violation with instance pointers where the library gives them; count not part of the contract. Set-based matching rule adopted into §9.5.
6. case.json, snapshot.json, files/<side>/<path>, reviewstate.json blessed in §9.5 as Samwise defined them.
7. INV-RS-4 confirmed consumer rule; moved out of the validator table; WI-10 negative-case requirement exempts it (M0-plan updated).
8. ?side=head rejected (one accepted spelling per side). Raw byte outside unreserved (e.g. '+') in a pr:// path rejected; full segment grammar added. Both are INV-LNK-1.

Corpus changes required: lnk-1-side-base-link-to-added-file expected.json drops INV-ANC-2 (INV-LNK-1 only). Suggested additions (not required): negative cases for ?side=head and a raw '+' in a pr:// path; a story with schemaVersion "2.0" expecting INV-VER-1 only.

Versioning: no schemaVersion change. Valid/invalid set of documents is unchanged except the pr:// grammar now explicitly rejects two forms that the previous grammar already did not produce (it said "each segment percent-encoded" and "no other query parameters"); this is clarification of existing intent, not a loosening or a new constraint on canonical output.

Also: docs/PLAN.md §3 and §8 no longer say "reuse gh auth token"; aligned with threat model T-CR-1 and WI-05 (prtool never reads or holds the gh token).

**Amended (2026-12-10):** README revision ef6e299 (approved by Elrond below) adds to ruling 2 the f1- selection bullet (INV-COV-6 only; INV-COV-5 and INV-COV-7 not evaluated), defines "already reported" as a named prerequisite rule having reported that input, and sets the stage-1 gate (ruling 4) to ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$. The $defs/path trailing '/' and duplicate schemaVersion keys are ruled in Gandalf's schema rulings for WI-04 below.

### 2026-12-10: WI-16 review of WI-10 validator corpus (Samwise, 6745395): REJECT, 1 required change (W10-R1: INV-RS-4 exemption unratified); assumption-based cases flagged for Gandalf

#### 2026-12-10T19-04-08: WI-16 review of WI-10 validator corpus (Samwise, 6745395): REJECT, 1 required change (W10-R1: INV-RS-4 exemption unratified); assumption-based cases flagged for Gandalf
**By:** elrond
**What:** WI-16 review of WI-10 validator corpus (Samwise, 6745395): REJECT, 1 required change (W10-R1: INV-RS-4 exemption unratified); assumption-based cases flagged for Gandalf
**References:** samwise, gandalf, gimli, docs/M0-plan.md WI-10, docs/schema/README.md, decision bb6e437e
**Why:** Verdict: REJECT (WI-16 gate, WI-10, branch m0/wi-10-validator-cases, commit 6745395, base c001bc1).

Verified in a scratch clone at 6745395: restore --locked-mode OK; build -c Release -warnaserror 0 warnings; dotnet test --solution PrTooling.slnx -c Release = 364 total, 348 passed, 16 skipped, 0 failed; dotnet format --verify-no-changes clean; eng/check-fixtures-paths.sh OK; eng/gitleaks.sh install (checksum verified) + history: no leaks. Hygiene: only example-org/example-repo, repeated-digit SHAs, PR numbers 42/7/8, placeholder names; no hosts, emails or people. All WI-10 named edge cases present. Independent reference (own diff parser, HunkRef, fingerprint, COV-1..4) agrees with every one of the 96 cases, and every expected pointer resolves in its document. Spot-checked negatives per family (SCHEMA, VER, DIFF, ID, COV, ANC, KIND, GRP, LNK, TOUR, RS): each is a single real violation of the stated code. Mutations: removing the only COV-6 negative, dropping GRP-6 from the positive exercises, and adding INV-GRP-9 to the README each fail Every_documented_code_has_a_positive_and_a_negative_case. A validator that accepts a negative case fails the matcher (missing code). Skipping the run theory is allowed: WI-10 acceptance (c) is "green once WI-04 lands".

Required:
W10-R1 [Gandalf to rule; Samwise only if the ruling needs cases] INV-RS-4 has no positive and no negative case. WI-10 requires both for every INV-* code, and the README intro says the validator enforces every INV-* rule. The exemption is technically sound: §9 gives ReviewState validation no head SHA, and the RS-4 wording is a consumer rule. But it rests only on Samwise's own pending inbox entry. To clear it, record a ruling that amends README §8/§9 (RS-4 is a consumer rule with no validator code) or WI-10 (a). Then no corpus change is needed. If the ruling instead adds a prRef input to ReviewState validation, Samwise adds the cases.

Flagged assumptions (the README is silent; no change required unless Gandalf rules otherwise):
- Umbrella dual reporting (listed): anc-1-inverted-comment-anchor, anc-2-lines-on-empty-file, anc-2-old-path-on-head-side, lnk-4-comment-anchor-unresolved (ANC + LNK-4); anc-1-inverted-tour-anchor, anc-2-line-past-end-of-file, anc-2-path-not-in-diff (ANC + TOUR-1); lnk-1-side-base-link-to-added-file (LNK-1 + ANC-2); lnk-1-inverted-link-range (LNK-1 without ANC-1).
- No cascade (listed): cov-4-unknown-hunk-ref, cov-4-file-ref-for-file-with-lines, grp-2-self-parent, grp-2-unknown-parent, diff-2-hunk-count-mismatch (no DIFF-1).
- NOT listed in the corpus README conventions: cov-6-file-unit-with-selection (no INV-COV-5 for a range on an f1- change, which has no hunk span); grp-3-parent-cycle (no INV-GRP-5, although g3 is its own ancestor under the cycle); anc-1-inverted-change-anchor (no INV-ANC-3 for an inverted range whose endpoints lie in the span); id-1-duplicate-group-id (no cascade from the ambiguous id).
- Set-based matcher: counts are not compared, and a spurious extra violation of an expected code at another node passes. This is a defensible reading of §9, but it is still an assumption.

Advisories: (A1) add the four unlisted conventions to fixtures/synthetic/validator/README.md, so Gandalf's ruling covers them. (A2) Consider a stricter matcher rule: when every expected entry for a code is pinned, every reported violation of that code must match a pinned pointer. (A3) The placeholder tripwire checks owner and repo only, not the SHAs or the diff text. The manual sweep is clean.

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's re-review APPROVE on Galadriel's e937d7e below; W10-R1 is cleared. See "WI-10 re-review (Galadriel e937d7e ...): APPROVE ..." (Elrond).

### 2026-12-10: WI-16 review of WI-03 (core types, 75c91f0): REJECT, 2 required test changes (W3-R1 RepoPath boundary tests, W3-R2 null-element guard tests); revision by Samwise; DiffSide/Side and path-rule reconciliation stays with WI-04 (Gimli)

#### 2026-12-10T19-05-46: WI-16 review of WI-03 (core types, 75c91f0): REJECT, 2 required test changes (W3-R1 RepoPath boundary tests, W3-R2 null-element guard tests); revision by Samwise; DiffSide/Side and path-rule reconciliation stays with WI-04 (Gimli)
**By:** elrond
**What:** WI-16 review of WI-03 (core types, 75c91f0): REJECT, 2 required test changes (W3-R1 RepoPath boundary tests, W3-R2 null-element guard tests); revision by Samwise; DiffSide/Side and path-rule reconciliation stays with WI-04 (Gimli)
**References:** legolas, samwise, gimli, gandalf, docs/M0-plan.md WI-03, docs/schema/README.md §1 §7 §8, decision d2042a86, elrond WI-02 review W2-R1/W2-R2
**Why:** Verdict: REJECT (commit 75c91f0 on m0/wi-03-core-types, base c001bc1). Both required changes are test-only. The implementation behaved correctly on every probe.

Gates, all run by Elrond in a fresh scratch clone at 75c91f0:
- Locked restore OK.
- Build with -warnaserror: 0 warnings.
- `dotnet test --solution PrTooling.slnx -c Release`: 418 total, 403 passed, 15 skipped, 0 failed.
- `dotnet format --verify-no-changes`: clean.
- `restore --force-evaluate` leaves the tree clean, so the lock files reproduce byte for byte. LockFileProjectGraphTests is green.
- gitleaks 8.30.1 is checksum-verified, and the history scan finds no leaks.
- The diff passes the hygiene grep.
- CsCheck 5.0.2 is pinned in Directory.Packages.props. Its nuspec says Apache-2.0 with no dependencies, and it is referenced only by Core.Tests.
- Core has no package references and no I/O APIs in source (ADR-0001 §4 met).

Acceptance, with the mutation that proves each test bites:
- (a) Round-trip. ExampleRoundTripTests checks the canonical fixed point plus JsonNode.DeepEquals against the example. Property order is pinned by SchemaConformanceTests against the schema files, and the exact canonical text is pinned too. Switching the encoder to Default fails 3 tests. Writing lowercase hex in pr:// fails 4.
- (b) INV-VER-1. Removing the version-first check fails 1 test.
- (c) Unknown properties. Removing UnmappedMemberHandling fails 18 tests at every object level. Removing AllowDuplicateProperties fails 1, and removing RespectNullableAnnotations fails 3.
- IntervalSet. Not merging touching intervals fails 6 tests, and letting TryFromNormalised accept touching intervals fails 2.
- The pr:// '%2F' rejection, the ?side=base output and the tour-step oneOf each fail tests when removed.

Required:
- **W3-R1. RepoPath's stated clauses are untested.** The rule has three clauses with no test: the 4096 code-point bound, counting by code points rather than UTF-16 units, and the leading-'/' rejection. Mutations that remove the length check (M1), count UTF-16 units (M2) or drop the leading-'/' check (M3) each pass the whole suite. RepoPath backs decision d2042a86 clause 4 ("pr:// parse checks ... the schema patterns for ... path"). It is also the rule WI-04 is to consolidate onto, and the bar WI-02 was held to in W2-R2. Add these cases: 4096 accepted, 4097 rejected, 3000 astral code points accepted (8000 UTF-16 units) and 4097 astral rejected. Add "/a" rejected both directly and via `pr://.../sha//a`, and "a/" accepted, to pin the schema's trailing-'/' behaviour.
- **W3-R2. Six of the ten null-element guards are untested.** These guards implement decision d2042a86 clause 1. Removing the guards for groups, comments, tours, changes[].selection, groups[].changeIds and reviewedRanges (M5) passes the suite. A probe proved that each one then accepts a JSON null element. Extend Null_list_element_is_rejected and Null_interval_is_rejected to cover every guarded list.

Revision owner: per reviewer-protocol lockout, not Legolas. Recommend Samwise, who owns the property, validator and golden tests. Gimli is the designated WI-03 reviewer and has his own open WI-02 revision.

Advisories (not required):
1. The LF writer option is unenforced in CI. CI is ubuntu-only, and Environment.NewLine is already "\n" there, so deleting NewLine="\n" passes (M9). Pin it with a reflection or white-box assertion, or add a Windows CI leg.
2. The UTF-8 byte order mark is written as an invisible U+FEFF inside `"..."u8` literals in PrToolJson.StripBom and two tests. Spell it as explicit bytes (0xEF, 0xBB, 0xBF) so reviewers can see it.
3. RepoPathGen filters its output with RepoPath.IsValid. A regression that wrongly rejects valid paths would silently shrink the generator. The explicit positive cases in W3-R1 offset this.
4. The pr:// and canonical-writer properties are round-trip and fixed-point laws, which is what README §7.1 specifies. They are not an independent oracle, so encoding correctness rests on the exact-text examples, which do pin it. The IntervalSet properties do use an independent HashSet<int> line model.

Cross-branch (WI-02 1e6e982):
- Core.Diff.DiffSide and Core.Model.Side are in different namespaces, so they do not conflict at compile time. They are a semantic duplicate: two public enums for schema $defs/side.
- The branches also carry two implementations of the schema path rule. They currently differ on trailing '/': RepoPath accepts "a/", as the schema pattern does, and the WI-02 parser rejects it.
- Reconciliation stays as recorded in the WI-02 review. WI-04 (Gimli) collapses the code to Model.Side and RepoPath.IsValid after both branches merge.
- Gandalf decides whether the schema should forbid a trailing '/'. If he tightens the schema, RepoPath and its W3-R1 test change with it.
- This duplication is not a reason to reject WI-03.

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's re-review REJECT on 14712bc (W3-R1 and W3-R2 cleared) and then by Elrond's round-3 APPROVE on Gandalf's 7f83314 below. See "WI-03 round 3 (Gandalf 7f83314): APPROVE ..." (Elrond).

### 2026-12-10: WI-16 re-review of WI-02 (diff parser, 429c68b): REJECT, 1 required change (W2-R3 '.' segment clause untested); W2-R1 and W2-R2 cleared

#### 2026-12-10T19-06-45: WI-16 re-review of WI-02 (diff parser, 429c68b): REJECT, 1 required change (W2-R3 '.' segment clause untested); W2-R1 and W2-R2 cleared
**By:** elrond
**What:** WI-16 re-review of WI-02 (diff parser, 429c68b): REJECT, 1 required change (W2-R3 '.' segment clause untested); W2-R1 and W2-R2 cleared
**References:** legolas, gimli, gandalf, docs/M0-plan.md WI-02, docs/schema/README.md, m0/wi-02-diff-parser 429c68b
**Why:** Verdict: REJECT (commit 429c68b on m0/wi-02-diff-parser; Legolas revision on top of 1e6e982).

Scope: `git diff 1e6e982 429c68b --stat` touches only src/PrTooling.Core/Diff/DiffParser.cs (IsValidPath and the MaxPathLength doc comment) and the new tests/PrTooling.Core.Tests/Diff/DiffPathRuleTests.cs. Nothing else in WI-02 changed.

Gates, run by Elrond in a scratch clone at 429c68b: fixtures path check OK. gitleaks history scan finds no leaks. restore --locked-mode OK. Build with -warnaserror has 0 warnings and 0 errors. `dotnet test --solution PrTooling.slnx -c Release`: 307 total, 292 passed, 15 skipped, 0 failed. dotnet format --verify-no-changes is clean.

W2-R1 is cleared. IsValidPath counts code points (UTF-16 units that are not low surrogates). The "surrogates are paired" premise holds, because every line and every unquoted name passes Utf8.IsValid before decoding. The count matches WI-03 RepoPath.IsValid in 75c91f0.
W2-R2 is cleared for the clauses it named. Each mutation in a scratch clone failed the suite: UTF-16 length (3 failures), length check removed (3), off-by-one >= (3), control check removed (5), c<0x1F (1), DEL removed (1), CR/LF only (3), empty-segment check removed (2, including Leading_slash_is_rejected), and c<=0x20 (10). The backslash and '..' clauses were already covered by DiffMalformedTests.

Schema check: Gandalf's commit 2525eac changes only docs/schema/README.md, M0-plan.md and PLAN.md. No schema JSON changed. The new enc-path grammar (7.1) covers pr:// links, not diff paths. "INV-DIFF-2 suppresses INV-DIFF-1" is a validator ordering rule, not a parser rule. So 2525eac adds no WI-02 requirement.

Required:
W2-R3. The '.' segment clause of the stated path rule has no test. If `segment is "" or "." or ".."` becomes `segment is "" or ".."`, the whole Core suite still passes. A probe confirms the clause is reachable: `diff --git a/./x b/./x` and `diff --git a/x/. b/x/.` with a mode change are rejected today and accepted under the mutation. Fix: add one '.' case (leading or trailing segment) to DiffPathRuleTests or the malformed corpus, asserting a single INV-DIFF-2 at line 1. This is the gap W2-R2 described ("would deleting this check fail a test?"). I missed it in round 1 because I listed examples rather than every clause. The commit message says "test every path-rule clause", which is not yet true.

Advisories (do not block):
A1. The parser and RepoPath still disagree on a trailing '/' ("a/"). The parser rejects it; RepoPath and the schema pattern accept it. This is still for Gandalf (schema text) and WI-04 (single shared rule).
A2. Interior "//" has no direct test. It is the same code clause as the leading '/' case, which is covered. Add it with W2-R3 if convenient.
A3. DiffSide vs Model.Side, and IsValidPath vs RepoPath: the deferral to WI-04 stands, as recorded.

Revision: any agent other than Gimli (locked out). Legolas may continue. The change is one test case. A re-review will check only that the '.' mutation now fails and that the gates stay green.

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's round-3 APPROVE on 9ab0194 below; W2-R3 is cleared. Advisory A1 (trailing '/') is ruled in Gandalf's schema rulings for WI-04 below; A3 (WI-04 consolidation) stands.

Supersedes Elrond's WI-02 REJECT (1e6e982) above.

### 2026-12-10: Review of schema clarifications (2525eac, m0/schema-clarifications): REJECT, 1 required change (SC-R1: the no-cascade list omits COV-6 suppressing COV-5/COV-7, which the WI-10 corpus already relies on; "earlier rule" is undefined)

#### 2026-12-10T19-08-12: Review of schema clarifications (2525eac, m0/schema-clarifications): REJECT, 1 required change (SC-R1: the no-cascade list omits COV-6 suppressing COV-5/COV-7, which the WI-10 corpus already relies on; "earlier rule" is undefined)
**By:** elrond
**What:** Review of schema clarifications (2525eac, m0/schema-clarifications): REJECT, 1 required change (SC-R1: the no-cascade list omits COV-6 suppressing COV-5/COV-7, which the WI-10 corpus already relies on; "earlier rule" is undefined)
**References:** gandalf, samwise, legolas, gimli, docs/schema/README.md, docs/PLAN.md, docs/M0-plan.md WI-10, WI-03, WI-04
**Why:** Verdict: REJECT, 1 required change. Everything else passes.

SC-R1 (required): §9.3 "No cascades" starts with "A rule is not evaluated against an input that an earlier rule has already reported", and "earlier" is not defined (table order or stage order?). The concrete list omits one cascade the corpus already depends on. Corpus case cov-6-file-unit-with-selection (an f1- change with a head selection L1) expects INV-COV-6 only. INV-COV-5 says every selection range "lies entirely inside the hunk span", and an f1- ref has no hunk span, so a literal WI-04 implementation also reports COV-5 and fails the case. Gandalf's ruling 2 says the list "Matches corpus", and in this case it does not. Fix: add a bullet saying that a change with an f1- hunkRef and a selection reports INV-COV-6 only, and that INV-COV-5 and INV-COV-7 are not evaluated for that selection. Also define "earlier", or reword it as "a rule that has already reported this input". Per the lockout rules, the coordinator assigns the reviser. The edit is a single bullet.

Passed:
(1) Rulings 1 and 3-8 are consistent and implementable. Base plus umbrella codes, pr:// failures reporting LNK-1 only, and change anchors never reporting ANC-2 are consistent across §5, §7.3 and §9.3. Stage order and short-circuit (§1, §9.2) are consistent, and ReviewState stages are defined. The INV-SCHEMA contract and the set-based matching rule match ViolationMatcher. RS-4 moved to prose as a consumer rule, and the M0-plan exemption matches the harness ExemptCodes. The harness's code regex still finds the same 37 codes in the new README.
(2) The no-bump claim holds. The schema's link pattern (pr://[^\s]+) and the schemaVersion pattern are unchanged, so INV-SCHEMA validity is identical. `?side=head` never matched the old ABNF, which had the literal [ "?side=base" ]. A raw '+' contradicted the old Path encoding bullet: every byte outside unreserved "is written as %XX", and the only parser leniency it listed was lowercase hex. These are clarifications of stated intent, not a tightening under §1. The RFC 3986 pchar reading made it a judgment call. No v1.0 document exists outside the repo, and no example or corpus case is affected. The reordered stages and narrower ANC-2 scope change only which codes report, not the valid/invalid set.
(3) Both examples' pr:// links match the new grammar. All corpus links match except the two intended negatives (leading-zero line, ?view=raw).
(4) PLAN §3 and §8 now agree with T-CR-1, T-CR-2, WI-05 and redaction-spec test 39. Remaining "gh auth token" mentions are the threat-model asset row (it describes where the token comes from) and a squad tooling skill, both out of scope.
(5) Hygiene is clean: no personal data, hosts or secrets in the diff, and git diff --check passes.

Advisories:
A1: The stage-1 gate ^[0-9]+\.[0-9]+$ admits leading zeros. State that MAJOR and MINOR compare as integers, with arbitrary size, so "01.0" and "1.00" pass stage 1 and fail INV-SCHEMA, while "99999999999999999999.0" is INV-VER-1.
A2: In §9.3, "reports INV-ANC-1 or INV-ANC-3" should read "and/or". Both can fire, because a path is still checked after an ANC-1 failure.
A3: The commit message says "validity of every document is unchanged", while the decision text concedes "except two forms". Pick one framing: "never admitted by the grammar".
A4: §7.1 says "/ ... is never encoded", but the rejection list omits %2F. Add it, since the grammar alone admits it.
A5: The intro says sections "2 to 9" are normative. Section 1 holds the INV-VER-1 reader rule, so the range should start at 1.

Downstream impacts (not grounds for rejection):
D1 Legolas WI-03 (75c91f0): PrLink already rejects ?side=head, any query other than side=base, raw bytes outside unreserved, %2F, bad %-escapes and empty paths. It conforms, and it accepts lowercase hex. The PrLink doc comment still says "start > end is INV-ANC-1, which the validator reports". The rule is now INV-LNK-1 only for links: fix the comment, and decision item 4 of legolas WI-03. Its grammar comment is stale ("each segment percent-encoded"). A trailing "/" (an empty last segment) passes RepoPath. The outcome is still LNK-1 at resolution, but the parse is looser than the grammar.
D2 Legolas WI-03: SchemaVersionPolicy.IsSupported returns an INV-VER-1 failure for strings that are not MAJOR.MINOR ("1", "", "v1.0") and for leading zeros ("01.0", "1.00"). README §9.2 says stage 1 is silent on non-N.N shapes (they go to INV-SCHEMA), and under the numeric reading "01.0" and "1.00" are INV-SCHEMA too. The version-first reader and the validator hook (named in legolas's decision) therefore report the wrong code for these inputs. Non-string versions are already skipped correctly, and numeric overflow is already treated as VER-1, as the README requires. The overall order (VER-1 before strict deserialisation) matches.
D3 Samwise WI-10 (6745395): lnk-1-side-base-link-to-added-file/expected.json must drop INV-ANC-2 (LNK-1 only). This is the only expected.json that changes. Spot-checked against the new rules, all consistent: ANC/LNK/TOUR (anc-1/anc-2 comment and tour cases carry base plus umbrella codes, lnk-1-inverted-link-range and lnk-4 are correct), GRP cascades (grp-2 self and unknown parent: g0 keeps child g1, so no GRP-6, and g2 is no one's sibling; grp-3 cycle g3/g4 has no GRP-4/5/6), COV-4 (an extra change added to a valid story, so no COV-1; ANC-3 and KIND are skipped), DIFF (diff-2 cases have no snapshot.json, so no DIFF-3; DIFF-1 is suppressed), and VER (both cases use "1.1", the same under either order). cov-6-file-unit-with-selection depends on SC-R1. Optional additions: "2.0" → VER-1 only, ?side=head, a raw '+', %2F, "1.00" → INV-SCHEMA (after A1).

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's re-review APPROVE on ef6e299 below; SC-R1 is cleared and advisories A1-A5 are applied. See "Re-review of schema clarifications (ef6e299 on 2525eac ...): APPROVE ..." (Elrond).

### 2026-12-10: WI-R1 redaction engine: spec ambiguities resolved (record shape, columns, severities, idempotence rules, PEM views, known-public set pending WI-14, exclusion API)

#### 2026-12-10T19-09-13: WI-R1 redaction engine: spec ambiguities resolved (record shape, columns, severities, idempotence rules, PEM views, known-public set pending WI-14, exclusion API)
**By:** galadriel
**What:** WI-R1 redaction engine: spec ambiguities resolved (record shape, columns, severities, idempotence rules, PEM views, known-public set pending WI-14, exclusion API)
**References:** docs/security/redaction-spec.md, docs/M0-plan.md WI-R1, faramir, gimli, samwise, elrond, branch m0/wi-r1-redaction f4003c8
**Why:** Resolved while building WI-R1 (branch m0/wi-r1-redaction, commit f4003c8). Faramir to confirm at sign-off (WI-15).

1. RedactionRecord keeps the spec fields and adds three value-free fields: Redacted (false only for flag-only KNOWN_PUBLIC records), FileLine (line number on the record's side for diff body lines; = Line for non-diff input; null for diff header lines) and Change (added/removed/context for diff hunk lines). Line is the 1-based line of the input text. WI-07s builds SecretFinding from Path/Side/FileLine/Change.
2. Columns: 1-based UTF-16, StartCol inclusive, EndCol exclusive, measured on the redacted line including the diff prefix. Scan-only mode returns exactly the redact-mode records.
3. Severities not given by the spec: UNSCANNABLE = LOW (a limit hit, summary count; the line is still replaced at egress), EXCLUDED_FILE = INFO. Multi-line PRIVATE_KEY blocks emit one record per line, all with the block's id.
4. Idempotence (§8 test 31) needed three rules the spec does not state: (a) the 8,192 line cap counts the line without existing placeholders (placeholders can lengthen a line); (b) per-line detection runs to a fixpoint (max 8 rounds, then the line becomes UNSCANNABLE, fail closed), because a replacement can create a \b or delimiter boundary for a neighbouring token; (c) line-context rules (cert/pfx line filters, integrity-line rule, CERTIFICATE_BLOB severity) are evaluated with placeholders masked, so a category name like CERTIFICATE_BLOB cannot satisfy a "cert" filter on a second pass. Also: the inline private-key span is never dropped for overlapping an existing placeholder (otherwise a surviving BEGIN marker starts a multi-line block on the next pass). The property tests found (b), (c) and the PEM case; 90k samples per property green after the fixes.
5. §3.1 "per file / per hunk side" in diffs: per hunk, a head view (context + added lines) and a base view (context + removed lines); a context line in blocks on both sides takes the head view's id. Runs of unrecognised (plain) lines form their own view. Unrecognised lines in diff input are scanned in full (fail closed). Diffs without "diff --git" lines (---/+++ pairs) are understood.
6. Known-public emulator values (§3.7): the built-in SHA-256 set is EMPTY until WI-14 (b) (Faramir) delivers the hashes with sources; meanwhile emulator keys are redacted (over-redaction, the accepted direction). The mechanism is in place and tested through an internal test-seam constructor. Applies to any detector's span value. WI-14 (b) should land the hashes in src/PrTooling.Redaction/Allowlists.cs (KnownPublicValues.DefaultSha256).
7. §3.8 API: IRedactor.ExcludeFiles(diff, excludedPaths) returns the raw diff with only the line-preserving EXCLUDED_FILE replacement (for diff.patch) plus ExcludedFile entries; Redact(DiffText) applies the same exclusion. FileExclusion.Classify(path, isBinary, content) classifies touched files; a .pem/.crt with no content supplied is excluded (fail closed). Caller-supplied paths (RedactionContext.ExcludedPaths) get reason "private-key-pem" for .pem/.crt, else "caller-excluded". A modified excluded file is listed once per side (base and head). Binary entries are excluded with reason "binary" (extension wins: a .pfx is "key-material-extension"); GIT binary patch data lines are replaced too. Empty body lines are left as-is so the prefix shape is unchanged.
8. Key: IRedactionKeyProvider.GetKey() returns a RedactionKey (not raw bytes): FromBytes requires exactly 32 bytes and fails closed with a message that states no actual length; ToString is constant; Dispose zeroes the copy; CreateEphemeral() is the in-memory key for `prtool llm ping` only.
9. RedactionPolicyVersion lives at RedactionPolicy.RedactionPolicyVersion ("1.0.0"); RedactedText.PolicyVersion and RedactionContext.PolicyVersion are read-only.
10. Fail closed: every engine fault becomes RedactionException with a fixed message (exception type name only) and NO inner exception, since an inner message could quote input. Inputs over 20 MiB of UTF-8 are rejected.
11. Test 40 construction clauses: shape checks in PrTooling.Redaction.Tests; the "declared only in PrTooling.Redaction" scan over all src assemblies added to Architecture.Tests RedactionBoundaryTests.
12. Not in WI-R1 (forward): the prompt builder that concatenates RedactedText with constant templates (redaction-spec §4) must live in PrTooling.Redaction because only it can construct RedactedText; until then callers can concatenate .Text and re-redact (idempotent). Owner: WI-08/WI-09 (Galadriel).
13. CsCheck 5.0.2 added to Directory.Packages.props (per the 2026-12-09 CsCheck decision); only Redaction.Tests references it.

**Status (2026-12-10):** open. Faramir's WI-15 BLOCK (B1-B4; items 4 and 7 partly rejected) and Elrond's WI-16 REJECT (R1-R6) below are unresolved.

### 2026-12-10: WI-02 round-3 re-review (9ab0194 on 429c68b): APPROVE. W2-R3 cleared; no required changes

#### 2026-12-10T19-10-41: WI-02 round-3 re-review (9ab0194 on 429c68b): APPROVE. W2-R3 cleared; no required changes.
**By:** Elrond
**What:** WI-02 round-3 re-review (9ab0194 on 429c68b): APPROVE. W2-R3 cleared; no required changes.
**References:** WI-02, W2-R3, Gandalf, 9ab0194, 429c68b
**Why:** Scope: `git diff 429c68b 9ab0194 --stat` shows 1 file, tests/PrTooling.Core.Tests/Diff/DiffPathRuleTests.cs, +8 -0. The commit is test-only and adds the theory Dot_segment_is_rejected ("./x", "x/.").

W2-R3 (the '.' segment clause was untested) is cleared. I ran the mutation in a scratch clone: removing "." from `segment is "" or "." or ".."` in DiffParser.IsValidPath fails both new cases (309 total, 2 failed). At 429c68b the same mutant survived.

x//y coverage claim: confirmed. Removing "" from the segment clause fails DiffMalformedTests "empty path segment" (a/x//y) and DiffPathRuleTests.Leading_slash_is_rejected. No separate x//y test is needed.

Equivalent-mutant claim: sound. Mutating `path.Length == 0` to the dead `path.Length < 0` passes the suite (294/0). For "", the character loop does nothing, the code-point count is 0, and "".Split('/') returns [""], so the empty-segment clause still returns false. Every input gets the same result, so the mutant is equivalent and does not indicate a test gap. Advisory only, and optional: the guard is redundant and could be removed or commented as a fast path. This is not a requirement.

Gates, run on a fresh clone at 9ab0194:
- locked restore: OK
- build -c Release -warnaserror --no-incremental: 0 warnings, 0 errors
- dotnet test --solution PrTooling.slnx -c Release: 309 total, 294 passed, 15 skipped, 0 failed
- dotnet format --verify-no-changes: 0
- eng/check-fixtures-paths.sh: OK
- eng/gitleaks.sh history (pinned 8.30.1, checksum verified, tools dir in scratch): no leaks found

W2-R1, W2-R2 and W2-R3 are all cleared, with no open gaps against WI-02 or earlier verdicts. Conditions outside the code (green GitHub CI on the PR, the sign-offs the plan requires) still apply as for other WIs.

Supersedes Elrond's WI-02 REJECTs (1e6e982 and 429c68b) above.

### 2026-12-10: Re-review of schema clarifications (ef6e299 on 2525eac, m0/schema-clarifications): APPROVE, SC-R1 cleared, no required changes

#### 2026-12-10T19-12-58: Re-review of schema clarifications (ef6e299 on 2525eac, m0/schema-clarifications): APPROVE, SC-R1 cleared, no required changes
**By:** elrond
**What:** Re-review of schema clarifications (ef6e299 on 2525eac, m0/schema-clarifications): APPROVE, SC-R1 cleared, no required changes
**References:** bilbo, gandalf, samwise, legolas, docs/schema/README.md, WI-03, WI-04, WI-10
**Why:** Verdict: APPROVE. No required changes. This is a review only; only docs/schema/README.md changed (+10/-9).

SC-R1 is cleared. The §9.3 lead no longer depends on an undefined "earlier rule". "Already reported" now means that a named prerequisite rule (INV-COV-4, COV-6, ANC-1, GRP-2, or GRP-3 including a cycle on the parent chain) has reported that input, whatever order the rules run in. The new bullet gives an f1- change with a selection INV-COV-6 only; COV-5 and COV-7 are not evaluated, whether or not the ref exists. The COV-4 bullet's "still evaluated" list now limits COV-7 to h1- refs, which removes the conflict for a nonexistent f1- ref with a selection. I re-read every §9.3 bullet under the new lead and found no contradictions. ANC-1 still has its path checked, which matches A2's "and/or". The GRP-2 and GRP-3 bullets are unchanged. The ID-1 "converse" is consistent with the definition. Corpus case cov-6-file-unit-with-selection (an existing f1- unit with a head selection at L1, the same diff as valid-example, single mutation) now yields exactly {INV-COV-6}. It is the only corpus story with an f1- ref and a selection.

Advisories are applied without changing any ruling's substance:
- A1: the gate ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ is stricter than the loose regex I suggested. I accept it. It matches the MINOR form of both schemas' patterns (^1\.(0|[1-9][0-9]*)$), so "01.0", "02.0" and "1.00" fail stage 2 as INV-SCHEMA under either reading, and a version with no leading zero is never silently valid. "99999999999999999999.0" gives VER-1, with comparison as integers of any size. §1 and §9.2 agree. This confirms the brief Samwise received for WI-03 (D2).
- A2: "and/or" is applied, with the reason stated.
- A3: one framing sentence now covers the never-admitted forms.
- A4: %2F and %2f are added to the §7.1 rejections. No example or corpus link contains %2F.
- A5: the intro now reads "1 to 9".

Other checks passed:
- The INV code set is unchanged: 39 distinct tokens, identical before and after.
- The schemas and examples are unchanged; both examples use "1.0".
- The only corpus delta is still the known lnk-1-side-base-link-to-added-file case (drop INV-ANC-2; Samwise, D3).
- Hygiene is clean: no personal data, hosts or secrets in the diff.

Advisory (new, non-blocking):
- AV1: The last sentence of the f1- bullet ("The change's units are still its file unit ... evaluate the change as usual") reads oddly when the f1- ref does not exist. In that case the COV-4 bullet governs: no units, and COV-3, ANC-3 and KIND-1/2 are skipped. Suggest appending "(if the ref exists; otherwise the INV-COV-4 bullet applies)".
- Optional corpus additions remain as listed in the earlier review: "2.0" giving VER-1 only, "1.00" giving INV-SCHEMA, %2F, ?side=head, a raw '+', and a nonexistent f1- ref with a selection giving {COV-4, COV-6}.

Supersedes Elrond's schema-clarifications REJECT (2525eac) above.

### 2026-12-10: Correction to legolas WI-03 decision items 2 and 4 (commit 3d83771): reversed pr:// range is INV-LNK-1, not INV-ANC-1; stage-1 INV-VER-1 gate now follows README §9.2

#### 2026-12-10T19-13-16: Correction to legolas WI-03 decision items 2 and 4 (commit 3d83771): reversed pr:// range is INV-LNK-1, not INV-ANC-1; stage-1 INV-VER-1 gate now follows README §9.2
**By:** samwise
**What:** Correction to legolas WI-03 decision items 2 and 4 (commit 3d83771): reversed pr:// range is INV-LNK-1, not INV-ANC-1; stage-1 INV-VER-1 gate now follows README §9.2
**References:** legolas, elrond, gandalf, bilbo, gimli, docs/schema/README.md §1 §7.1 §9.2 §9.3, WI-03
**Why:** This corrects the legolas WI-03 decision (core types and serialisation choices) after Elrond's schema-clarifications review D1/D2. The changes are on m0/wi-03-core-types at 3d83771.

Item 4, corrected: pr:// parsing does NOT reject start > end. A reversed range in a link is INV-LNK-1 (README §9.3: any pr:// resolution failure reports INV-LNK-1 only). It is not INV-ANC-1. Known gap, left as is: a trailing empty segment ("a/") parses, because the path follows RepoPath / schema $defs/path. Its fate rides on the open trailing-'/' question (Gandalf).

Item 2, amended: INV-VER-1 runs only when schemaVersion is a string matching ^[0-9]+\.[0-9]+$. MAJOR and MINOR then compare as integers of any size, with no overflow exception. So "99999999999999999999.0" is INV-VER-1, and so are "02.0" and "1.01" (Elrond A1 reading). Everything else gets no VER-1 and is left to INV-SCHEMA: "1", "", "v1.0", non-strings, and supported values with leading zeros ("01.0", "1.00").
- The validator hook is now SchemaVersionPolicy.Classify(string?), which returns Supported, Unsupported (INV-VER-1) or Invalid (INV-SCHEMA).
- IsSupported is true only for Supported.
- The reader throws SchemaVersionException (Code INV-VER-1) only for Unsupported. Invalid strings get a plain JsonException tagged INV-SCHEMA after strict deserialisation.

Open point for Gandalf/Bilbo: the coordinator brief said the stage-1 shape has "no leading zeros". Elrond's A1 says the gate regex admits leading zeros and compares numerically. The two readings agree on every input listed in the brief. They differ only on "02.0", "1.01" and "00.0": VER-1 under A1, INV-SCHEMA under the brief. The code follows A1, and tests pin it. If the README revision chooses the other reading, it is a one-line change to the shape check plus three test rows.

**Superseded in part (2026-12-10):** the "open point" and the A1 leading-zero reading are withdrawn by Samwise's follow-up (14712bc) below, per the approved README ef6e299. The item 4 correction stands.

Amends Legolas's WI-03 decision items 2 and 4 above.

### 2026-12-10: WI-15 sign-off for WI-R1 (redaction engine, f4003c8): BLOCK, 4 required changes (B1-B4), 7 advisories. Galadriel's items: 1-3, 6, 8-13 CONFIRM; 4 and 7 partly REJECT; 5 CONFIRM with B1/B4

#### 2026-12-10T19-15-33: WI-15 sign-off for WI-R1 (redaction engine, f4003c8): BLOCK, 4 required changes (B1-B4), 7 advisories. Galadriel's items: 1-3, 6, 8-13 CONFIRM; 4 and 7 partly REJECT; 5 CONFIRM with B1/B4.
**By:** faramir
**What:** WI-15 sign-off for WI-R1 (redaction engine, f4003c8): BLOCK, 4 required changes (B1-B4), 7 advisories. Galadriel's items: 1-3, 6, 8-13 CONFIRM; 4 and 7 partly REJECT; 5 CONFIRM with B1/B4.
**References:** galadriel, elrond, samwise, gimli, gandalf, docs/security/redaction-spec.md, docs/M0-plan.md WI-R1, m0/wi-r1-redaction f4003c8
**Why:** Reviewed commit f4003c8 on m0/wi-r1-redaction (base c001bc1). Built and tested in an isolated `git archive` copy: 110/110 Redaction tests and the Architecture tests pass. gitleaks 8.30.1 (checksum verified): `history` reports no leaks. No literal secret shapes in src/ or tests/; all fakes are built at runtime. Adversarial probes were run in the scratch copy only; nothing was written to the worktree.

##### BLOCK: required changes

B1. WHAT: a PEM private key whose BEGIN line contains an escaped `\n` but no END marker is treated only as single-line. The engine redacts from the marker to the end of that line, and the following physical lines of the key body leak. Probes: the C# concatenation form (`"-----BEGIN ... KEY-----\n" +` / `"MIIE...\n" +` / ...) leaks every body line, in FileContent and in DiffText. Wrapped JSON leaks too. WHY: this is the most common way private keys appear in test code. The §3.1 state machine ("from the BEGIN line, redact every line through the END line") must not be skipped, and over-redaction is the accepted direction. HOW: use the inline-only path (IsInlineKey) only when the END marker is on the same line. Otherwise keep the inline span and also start the multi-line block: through the END line, or to the view boundary or the 200-line cap. Update the Case03 "without end marker" test, and add regression tests for the C# concatenation and wrapped-JSON forms (diff and file). Spec §3.1 will be amended to match (Faramir, as spec owner).

B2. WHAT: in a diff, a .pem/.crt entry with no BEGIN marker visible in the hunks (for example only body lines changed) is not excluded unless the caller passes ExcludedPaths. ExcludeFiles(diff) and Redact(DiffText) both returned the raw key body lines with 0 excludedFiles. WHY: the content is effectively missing, so this contradicts §3.8 and FileExclusion.Classify's own fail-closed rule. It is also a fail-open default for every caller that forgets the set. HOW: treat pem-like entries (old or new path) as excluded (reason private-key-pem) by default. A caller can clear them only affirmatively: for example `RedactionContext.ClearedPaths` / an `ExcludeFiles` parameter, filled only from Classify(path, false, content) == null with the content supplied. A BEGIN marker in the hunks still excludes a cleared path. Tests: partial .pem diff excluded with no set; cleared .crt not excluded; cleared path with BEGIN in the hunk still excluded.

B3. WHAT: the idempotence allowlist creates a bypass. (a) `Placeholder.Anywhere` and the §3.7 value regex accept any `[A-Z0-9_]+` category, so `[[REDACTED:<AWS access key id>:0123abcd]]` hides the key (probe: leaked). WI-R2 PII shapes such as PAN, account number and NI also fit inside the category field. (b) Filter() drops any candidate span that overlaps a placeholder-shaped string, even partially. So `amqp://user:[[REDACTED:JWT:0123abcd]]<password>@host` (and the password-before form) leaks the password. WHY: spec §2 defines CATEGORY as one of the §3 categories, not any upper-snake string. Dropping a partly-overlapping span is fail-open. LLM responses (E3) and re-redacted cache text are inputs that can contain placeholder-shaped text. HOW: (a) recognise a placeholder only when its category is in the closed RedactionCategories set. Apply this everywhere: Placeholder.Anywhere/Exact/IsPlaceholder, the Allowlists placeholder alternative, MaskPlaceholders and LengthWithoutPlaceholders. (b) Drop a span only when it lies wholly inside existing placeholders. Otherwise redact it: either the whole span or the residual segments outside the placeholders. Add P1/P2 as regression tests, and keep property 31 green at the current sample counts.

B4. WHAT: any line starting with `\` inside a hunk or after one is classified Marker and passes unscanned (probe: a `\ ghp_...` line leaked). Structured header lines are recognised by prefix only, so `index <anything>` passes unscanned (probe leaked). WHY: the spec leaves only the exact `\ No newline at end of file` untouched. Treating unknown input as a known non-scanned role is fail-open. HOW: Marker only for the exact text (with optional \r); otherwise scan the line (Plain). For `index`, mode, similarity and dissimilarity lines, require their structural shape (for example `^index [0-9a-f]+\.\.[0-9a-f]+( [0-7]{6})?$`); otherwise Plain. Path-bearing headers (diff --git, ---, +++, rename/copy, Binary files) stay unscanned per spec (see A2). Add tests for both.

##### Galadriel's items (the inbox entry lists 13, not 11)
1 CONFIRM: Redacted, FileLine and Change are value-free.
2 CONFIRM: columns are in redacted coordinates, so no length disclosure.
3 CONFIRM: UNSCANNABLE=LOW, EXCLUDED_FILE=INFO, one PEM record per line.
4 Partly REJECT. CONFIRM (a) the cap excludes placeholders, (b) the 8-round fixpoint then UNSCANNABLE, (c) context masking and the inline-PEM exception, each with placeholders limited to the closed category set (B3a). REJECT the implicit rule that drops any span overlapping a placeholder (B3b).
5 CONFIRM the head/base views and scanning unrecognised lines in full, subject to B1 (inline vs block) and B4 (marker and header classification).
6 CONFIRM: an empty KNOWN_PUBLIC set over-redacts, which is the correct direction until WI-14 (b). The internal test-seam constructor is acceptable (InternalsVisibleTo only to tests).
7 Partly REJECT. CONFIRM Classify failing closed on missing content, once-per-side listing, binary handling, extension precedence, GIT binary patch data and empty lines. REJECT the diff-path default for pem-like files with no visible BEGIN (B2).
8 CONFIRM: 32 bytes exactly, no actual length in errors, constant ToString, Dispose zeroes, disposed key fails closed as RedactionException. See A4.
9 CONFIRM.
10 CONFIRM: fixed message with the type name only, no inner exception, 20 MiB UTF-8 cap.
11 CONFIRM.
12 CONFIRM as a forward item for WI-08/WI-09. Re-redacting concatenated .Text is safe because redaction is idempotent and catches tokens formed across boundaries.
13 CONFIRM: CsCheck is test-only and locked.

##### HMAC placeholder
Without the key, a placeholder id cannot be used to confirm a guessed value; key secrecy is the control. The design also relies on: (i) the key never reaching an egress path, a sync folder or a backup. .prtool/ lives in the repo working tree, so cloud-synced checkouts are a risk; document this in WI-07s. (ii) Accepted linkability: the provider sees equal ids for equal values across PRs and runs. (iii) The 32-bit truncation: different values can collide (birthday bound about 65k values), which can only confuse, never leak, so §8 case 33 "different ids" is probabilistic. Anyone holding the key can confirm low-entropy guesses offline (relevant to WI-R2 passwords).

##### Advisories
A1 (spec, Faramir, WI-R2 with policy bump): the IntegrityLine rule skips AZURE_STORAGE_KEY on any line containing the word "integrity" (probe: `// integrity` comment leaked a storage key). Tighten to the `"integrity"\s*:` / `integrity\s*[:=]` forms.
A2 (spec): path-bearing diff header lines are unscanned per spec. Revisit if paths prove to be a carrier.
A3 DiffSide third copy: acceptable and required, because Redaction is BCL-only and cannot reference Core. Map at the WI-07s boundary with an explicit switch, not a cast. Add an Architecture test asserting the Core and Redaction enums have identical names and values once Core's lands. The WI-02/WI-03 duplication inside Core is a separate consolidation question for Gandalf.
A4 RedactionKey.CreateEphemeral is public and ungated. The WI-08 review must confirm only `llm ping` uses it.
A5 ComputeId's char[] copy (value.ToArray()) is not zeroed; it is best effort only, because strings hold the value anyway. Optional.
A6 RedactionException exposes a public (message, inner) constructor. Consider removing it so no caller attaches an inner exception.
A7 RedactedText.ToString returns Text (redacted), which is fine. Keep it that way and never add a ToString on any raw-input type.

### 2026-12-10: Follow-up to samwise correction 3422adfa: WI-03 stage-1 version gate now strict (no leading zeros) per approved README ef6e299, commit 14712bc

#### 2026-12-10T19-33-11: Follow-up to samwise correction 3422adfa: WI-03 stage-1 version gate now strict (no leading zeros) per approved README ef6e299, commit 14712bc
**By:** samwise
**What:** Follow-up to samwise correction 3422adfa: WI-03 stage-1 version gate now strict (no leading zeros) per approved README ef6e299, commit 14712bc
**References:** legolas, elrond, bilbo, gandalf, gimli, decision 3422adfa, docs/schema/README.md §1 §9.2 (ef6e299), WI-03
**Why:** This supersedes the "open point" in decision 3422adfa (the correction to Legolas's WI-03 items 2 and 4). Bilbo's README revision ef6e299 is approved by Elrond. It sets the stage-1 gate to ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$, and m0/wi-03-core-types at 14712bc implements it. SchemaVersionPolicy.Classify returns Invalid (INV-SCHEMA, no INV-VER-1) for any MAJOR or MINOR part with a leading zero, so "02.0", "1.01", "00.0", "01.0" and "1.00" all get INV-SCHEMA. Parts that pass the gate still compare as integers of any size: "0.0", "0.9" and "10.0" are INV-VER-1, and so is "99999999999999999999.0". The A1 reading recorded in 3422adfa is withdrawn. Its item 4 correction (a reversed pr:// range is INV-LNK-1) stands.

Supersedes the open point in Samwise's correction to Legolas's WI-03 decision above.

### 2026-12-10: WI-05 implementation choices: prtool check command + exit code 3; gh resolved from absolute PATH entries only; gh child env pinned to github.com; config key validation scoped per command; fixtures/.prtool matched case-insensitively everywhere; group/other-writable parent refused even with sticky bit

#### 2026-12-10T19-34-10: WI-05 implementation choices: prtool check command + exit code 3; gh resolved from absolute PATH entries only; gh child env pinned to github.com; config key validation scoped per command; fixtures/.prtool matched case-insensitively everywhere; group/other-writable parent refused even with sticky bit
**By:** gimli
**What:** WI-05 implementation choices: prtool check command + exit code 3; gh resolved from absolute PATH entries only; gh child env pinned to github.com; config key validation scoped per command; fixtures/.prtool matched case-insensitively everywhere; group/other-writable parent refused even with sticky bit
**References:** faramir, elrond, gandalf, galadriel, docs/M0-plan.md WI-05 WI-07, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1, docs/security/threat-model.md T-CR-1 T-CR-3 T-CR-4 T-CR-8, docs/PLAN.md §3
**Why:** Branch m0/wi-05-gh-config (Gimli). Choices not fixed by M0-plan WI-05 / ADR-0001 §2.1, for Faramir's co-review:

1. CLI surface: `prtool check [owner/repo#n]` is the WI-05 startup check. It loads `allowedRepositories` (fetch key set), prints the config line, runs `gh --version` then `gh auth status --hostname github.com`, and with a PR checks the allowlist then `gh pr view n --repo o/r --json number`. Exit codes: 0 ready; 2 usage/config/refused (incl. repo not on list, invalid owner/repo#n); 3 gh prerequisite failure (not installed, not authenticated, timeout, non-zero exit). Exit 3 is new; WI-07 fetch should reuse it.
2. gh is resolved from absolute PATH entries only (ExecutableResolver), and ProcessRunner refuses a bare name. Reason: .NET Process on Unix resolves a bare file name against the app directory and the CURRENT DIRECTORY before PATH, so a `gh` planted in a benchmark checkout would run with the user's credentials. WI-07 git wrapper must use the same resolver.
3. gh child environment: GH_PROMPT_DISABLED=1, NO_COLOR=1, GH_PAGER="", GH_NO_UPDATE_NOTIFIER=1, GH_NO_EXTENSION_UPDATE_NOTIFIER=1, GH_SPINNER_DISABLED=1, GH_HOST=github.com; removes GH_REPO, GH_DEBUG, DEBUG, GH_FORCE_TTY, CLICOLOR_FORCE. Token variables are neither read nor changed (gh uses its own auth; T-CR-1). Pinning github.com matches the WI-07 fallback URL; a GHE user would need a new decision.
4. gh allowlist is a positive grammar (not a deny list): `--version`; `auth status [--hostname github.com]`; `pr view <n> --repo o/r [--json fields]`; `pr diff <n> --repo o/r [--name-only]`; `api repos/o/r[/path][?query] --method GET [--paginate]`. `--method GET` must be explicit; `--flag=value` forms, `{owner}` placeholders, absolute URLs, `..` segments, graphql, -f/-F/--input/-H/--hostname/--jq all refused. PR positional must be a number (a URL could name another repo). Repo matching is case-insensitive.
5. Key scoping: unknown keys, duplicate keys, malformed JSON and a non-object `llm` fail for every command; presence/emptiness/entry/placeholder checks apply only to the keys the command uses ("a command checks only the keys it needs"). So a placeholder llm host does not block fetch.
6. File checks, stricter than the ADR text: fixtures/.prtool matched case-insensitively on every OS (incl. Linux), on both the given and the link-resolved path; parent directory refused if group/other-writable even with the sticky bit (we cannot check file ownership without fstat uid, so /tmp-style dirs are refused outright); 64 KiB size cap; Unix open uses O_NOFOLLOW|O_CLOEXEC|O_NONBLOCK via a libc `open` P/Invoke (macOS, Linux x64/arm64; other Unix fails closed), mode checked on the handle, and the same bytes are hashed and parsed. Windows: link/reparse check on the path before open; mode check skipped (residual already recorded in T-CR-8).
7. Interim stderr redactor (WI-05 (b)) lives in PrTooling.GitHub behind IGhStderrRedactor; it over-redacts (GitHub token prefixes, credential labels, any 20+ char mixed alphanumeric word), cuts to one bounded line and withholds everything on a regex fault. Replace with the WI-R1 redactor when it lands. gh auth status output is always discarded.

PLAN conflict (not edited, per instruction): docs/PLAN.md §3 GitHub row says "reuse `gh auth token`" and §8 says credentials via "`gh auth token`". The threat model (T-CR-1) and WI-05 win: prtool never reads the token; `auth token` is refused by the allowlist. PLAN owner should amend.

**Status (2026-12-10):** open. Faramir's WI-15 BLOCK (B1; item 6 partly rejected) and Elrond's WI-16 REJECT (W5-R1 to W5-R3) below are unresolved.

### 2026-12-10: WI-16 review of WI-R1 redaction engine (Galadriel, f4003c8): REJECT, 6 test-only required changes (R1-R6)

#### 2026-12-10T19-35-25: WI-16 review of WI-R1 redaction engine (Galadriel, f4003c8): REJECT, 6 test-only required changes (R1-R6)
**By:** elrond
**What:** WI-16 review of WI-R1 redaction engine (Galadriel, f4003c8): REJECT, 6 test-only required changes (R1-R6)
**References:** galadriel, faramir, samwise, gimli, legolas, WI-R1, WI-14, WI-07s, branch m0/wi-r1-redaction f4003c8
**Why:** Verdict: REJECT. All 6 required changes are test-only. I found no production defect: throwaway probe tests confirmed the code is correct for R1, R2, R4 and R6.

Gates, run in a fresh clone of f4003c8: locked restore OK; -warnaserror build 0 errors; tests 270 total, 255 passed, 15 skipped, 0 failed (Redaction.Tests 110); format clean; gitleaks 8.30.1 install verified and history scan clean; fixtures path check OK.

Mutation results: about 85 mutations. Each failing mutation was killed by a named test. All RedactedText construction rules are defended: public/protected ctor, init or private setter, unsealed, struct, record, implicit conversion, JsonConstructor, an extra InternalsVisibleTo, and a RedactedText declared in Llm (Architecture.Tests) each fail a test. Also defended: 200-line PEM cap, PuTTY, escaped inline key, inline span over a placeholder, indent kept, fixpoint rounds, line cap (>), UTF-8 input cap, no inner exception, key length/ToString/ephemeral/disposed, HunkRef/dfp1 shape (DiffShape checked against the schema vectors, an independent oracle), the integrity-line rule, known-public flag, Redacted=false, and the policy version.

Required changes. Each one is a rule from the spec or from Galadriel's own decision that survives deletion or mutation:
R1 (decision item 4): (a) the line cap ignores existing placeholders: switching to content.Length survives. (b) the 8-round bound becoming UNSCANNABLE survives. Add a seam test, or amend the decision to say it is an unreachable defensive bound. (c) masking placeholders in line-context rules survives: deleting MaskPlaceholders passes all tests. The fixpoint hides it from case 31. Probe: an existing CERTIFICATE_BLOB placeholder plus a 220-character base64 run must stay unchanged. The "regression-tested" claim holds only for the boundary fixpoint and the inline-PEM bug. The CsCheck decision requires failing seeds to be committed.
R2 (decision item 5, spec 3.1): (i) no test covers a PEM key in removed lines. If the base view is never built, the body lines of a removed key go out raw and nothing fails. Removed lines still count. (ii) the rule that a context line takes the head id survives a swapped flush order. (iii) plain runs forming their own views survives. (iv) diffs without "diff --git" lines (---/+++ only) are untested.
R3 (decision item 7, spec 3.8): untested are (i) the "caller-excluded" reason, (ii) GIT binary patch data lines being replaced (making them unscanned headers survives), (iii) a binary non-key file in a diff being excluded with reason binary, and (iv) the classifier's extension-wins order.
R4 (spec 3.7 lockfile allowlist, a WI-R1 deliverable and the premise of case 8): the filename half is untested. Removing the whole filename check, or any one of pnpm-lock, package-lock, yarn.lock or .nupkg.metadata, survives, because the existing negatives also match the integrity-line rule. Removing the "integrity" word also survives.
R5 (decision items 3, 8, 9, 10): untested are UNSCANNABLE=LOW, EXCLUDED_FILE=INFO, Dispose zeroing the key, RedactionContext.PolicyVersion being read-only (making it init survives), and the fixed fault message (putting ex.Message into it survives; assert the exact message).
R6 (spec 4 step 4): merging adjacent spans survives (< in place of <=). Probe: a storage-key shape immediately followed by a JWT must give one placeholder.

Condition, not counted against Galadriel: the WI-R1 deliverable "emulator keys stored as SHA-256 hashes from WI-14" is not met until WI-14 (b) lands the hashes. WI-R1 cannot be closed before then.

Advisories:
A1: the CsCheck entry conflicts with Legolas's WI-03 Directory.Packages.props because the comment text differs. The version and lock contentHash are identical; align the comment.
A2: the third DiffSide copy is acceptable, because ADR §4 forbids Redaction referencing Core. The enum order matches Core's two copies. WI-07s should map explicitly (no casts). DiffLayout is a second diff parser, so WI-07s should add a differential test against the WI-02 parser for Side and FileLine.
A3: the redactor records hunk-header findings with FileLine null. WI-07s must handle them when building SecretFinding.
A4: UNSCANNABLE=LOW means a secret on an over-long line never triggers exit code 10. Faramir to confirm.
A5: detector boundaries and alternatives are loosely pinned. JWT {10,}, PAT {22,}, sk {20,}, ASIA, Entra 31, SAS ignore-case, code {20,}, sharedaccesssignature, auth {16,}, the cert p12/rawdata/cert words, DER {200,}, the " BLOCK" suffix, placeholder-word case-insensitivity, SAS_KEY_VALUE, and the $( ), %x% and #{ }# placeholder shapes all survive mutation. Add table-driven boundary tests.
A6: per-line record ordering is untested.
A7: property tests commit 400 iterations. The 90k figure was a local run; consider an environment-variable override.

### 2026-12-10: WI-10 re-review (Galadriel e937d7e on m0/wi-10-validator-cases): APPROVE, no required changes. W10-R1 cleared

#### 2026-12-10T19-36-24: WI-10 re-review (Galadriel e937d7e on m0/wi-10-validator-cases): APPROVE, no required changes. W10-R1 cleared.
**By:** Elrond
**What:** WI-10 re-review (Galadriel e937d7e on m0/wi-10-validator-cases): APPROVE, no required changes. W10-R1 cleared.
**References:** WI-10, W10-R1, Galadriel, Samwise, m0/schema-clarifications, e937d7e
**Why:** Verdict: APPROVE.

W10-R1 is cleared. The INV-RS-4 exemption now rests on approved text. Schema README §8 has the "Consumer rule INV-RS-4" paragraph, §9.1 says ReviewState input has no head SHA, and M0-plan WI-10 on m0/schema-clarifications (2525eac/ef6e299) now reads "Every INV-* code the validator checks ... (consumer rule INV-RS-4 is exempt: no document can violate it, README §8)". ExemptCodes and the corpus README cite those sections. No stale references to the author's own pending decision remain.

Case checks. Each new case was diffed structurally against valid-example (or against valid-lowercase-percent-encoding for raw-plus) and checked against the approved README:
- ver-1-major-too-new: the only mutation is "2.0". §1 and §9.2 say stage 1 stops, so the expected result is {VER-1 @ /schemaVersion}. Correct.
- schema-version-leading-zero-minor and -major: "1.00" and "01.0" fail the §9.2 stage-1 regex, so stage 1 is silent. The schema pattern ^1\.(0|[1-9][0-9]*)$ rejects both, so the expected result is {SCHEMA}. Correct.
- lnk-1-encoded-slash-in-path, lnk-1-explicit-side-head, lnk-1-raw-plus-in-path: in each, body and links are mutated identically, so INV-LNK-2 stays satisfied. The §7.3 extraction regex keeps '+', '?', '=' and '%'. §7.1 rejects each form, so the expected result is {LNK-1}. Correct.
- lnk-1-side-base-link-to-added-file: the expected result is now {LNK-1} only, per §7.3 and §9.3. Correct.
- cov-4-unknown-file-ref-with-selection: adds one change, c7 (f1-0000000000000000, a head selection, listed in ungroupedChangeIds). §9.3 bullets 1 and 2 give {COV-4 @ /changes/6/hunkRef, COV-6}. COV-3, COV-5, COV-7, ANC-3 and KIND-* are not evaluated. COV-1 and COV-2 hold because c1-c6 still cover every unit. Correct.
- A sweep of every multi-code expected.json found no conflicts with §9.2 or §9.3.

Fail closed. Three mutations were each caught:
- Dropping the RS-4 exemption fails the coverage test.
- Adding an RS-4 negative fails the stale-exemption test.
- Removing every VER-1 negative (including rs-ver-1-minor-too-new) gives "INV-VER-1: no negative case".

Gates, run in a scratch clone at e937d7e:
- check-fixtures-paths: OK.
- gitleaks history: no leaks.
- restore --locked-mode: 0.
- build -warnaserror: 0 errors, 0 warnings.
- test: 378 total, 362 passed, 16 skipped, 0 failed.
- dotnet format --verify-no-changes: exit 0.

Post-merge: m0/schema-clarifications (ef6e299) merges cleanly into the scratch copy (docs-only). After the merge, build and the full test run are green (378/362/16/0), and the README INV code set is unchanged.

Advisories (non-blocking):
1. cov-4-unknown-file-ref-with-selection could pin the COV-6 pointer (/changes/6/selection).
2. The 16 skipped per-case runs mean the expectations are not executed until WI-04 lands. Treat the first WI-04 run as the real check of the corpus.
3. Merge order: the schema branch must merge first, as planned. Before that, this branch's docs/schema/README.md still carries the old text, which the corpus README now cites by section.

Supersedes Elrond's WI-10 REJECT (6745395) above.

### 2026-12-10: WI-16 re-review of WI-03 (14712bc on 75c91f0): REJECT, 1 required change W3-R3 (pr:// parse accepts an empty last segment, against approved README §7.1); W3-R1, W3-R2, D2 cleared; D1 cleared except the trailing-'/' item; revision by Gandalf

#### 2026-12-10T19-36-49: WI-16 re-review of WI-03 (14712bc on 75c91f0): REJECT, 1 required change W3-R3 (pr:// parse accepts an empty last segment, against approved README §7.1); W3-R1, W3-R2, D2 cleared; D1 cleared except the trailing-'/' item; revision by Gandalf
**By:** elrond
**What:** WI-16 re-review of WI-03 (14712bc on 75c91f0): REJECT, 1 required change W3-R3 (pr:// parse accepts an empty last segment, against approved README §7.1); W3-R1, W3-R2, D2 cleared; D1 cleared except the trailing-'/' item; revision by Gandalf
**References:** samwise, legolas, gandalf, gimli, docs/M0-plan.md WI-03, docs/schema/README.md §1 §7.1 §9.2 (ef6e299), decision 3422adfa, decision c76bd42a, elrond WI-03 review W3-R1/W3-R2, elrond schema review D1/D2
**Why:** Verdict: REJECT. The branch is m0/wi-03-core-types, commits 3cc6515, 3d83771 and 14712bc on top of 75c91f0. There is one required change.

Gates (run in a fresh scratch clone at 14712bc):
- Locked restore OK.
- Build with -warnaserror: 0 warnings.
- Full test run: 483 total, 468 passed, 15 skipped, 0 failed.
- format --verify-no-changes: clean.
- gitleaks 8.30.1 history scan: no leaks.
- Scope: `git diff 75c91f0 14712bc --stat` shows 7 files, all in Core and Core.Tests (PrToolJson, SchemaVersionPolicy, PrLink, and the SchemaVersion, StrictReading, PrLink and RepoPath tests). There are no package, lock or project changes, and the hygiene grep is clean.

Cleared, with the mutations I ran myself:
- **W3-R1:**
  - Removing the length bound fails 4 tests.
  - Counting UTF-16 units instead of code points fails 2.
  - Dropping the leading-'/' check fails 4.
- **W3-R2:** I disabled each of the 12 NoNullElements call sites one at a time (the 10 PrStory lists plus reviewedRanges and intervals). Every one fails Null_list_element_is_rejected or Null_interval_is_rejected.
- **D2:** Classify and the reader match README §1 and §9.2 (ef6e299). Mutations:
  - Allowing leading zeros fails 13.
  - Reverting the pre-scan to the old behaviour, which threw on Invalid too, fails 10. It is caught by the unknown-property-first test and the INV-SCHEMA tests.
  - Removing the pre-scan fails 1 (VER-1 before an unknown property).
  - Making the post-read check throw a SchemaVersionException, or accept Invalid, fails 9 either way.
  - Dropping the equal-length digit compare fails 6.
  - Making the zero-target branch return 0 fails 10.
  - Accepting non-ASCII digits fails 3.
  - Changing the major compare from != to > fails 2.
  - Off-by-one in the minor compare fails 10.
  - IndexOf to LastIndexOf survives. It is equivalent: with more than one dot, either split leaves a '.' in one part, so the result is Invalid either way.
- **Reader error order (the reader's role in §9.2):** an Unsupported version throws SchemaVersionException (INV-VER-1) before strict deserialisation, so it short-circuits. Absent, non-string and Invalid-shape versions stay silent in stage 1. They surface as plain JsonExceptions with stage-2 (INV-SCHEMA) meaning: an unknown or duplicate property first, then the post-read shape check. This matches §9.2 for the reader. Which INV-SCHEMA fault is reported first is not specified by the README.
- **D1:** the PrLink doc comment now says INV-LNK-1 (§9.3). The grammar comment matches §7.1 verbatim, and the test is renamed. Samwise's correction 3422adfa records item 4. The trailing-'/' part of D1 is not cleared (W3-R3 below).

Required:
- **W3-R3. PrLink parses a pr:// URI whose path has an empty last segment.**
  - The defect: `pr://o/r/42@<sha>/a/` parses to path "a/". The approved README §7.1 (present since 2525eac, kept in ef6e299) says: "A string that does not match this grammar does not parse (INV-LNK-1). In particular, these are rejected: ... an empty segment". The grammar is `segment = 1*(...)`.
  - Status: the PrLink doc comment calls this a "known gap". RepoPathTests.Trailing_slash_is_accepted_as_the_schema_pattern_allows also asserts that PrLink.TryParse accepts it, so the behaviour is pinned the wrong way. D1 raised it ("the parse is looser than the grammar").
  - Why the open schema question does not block it: the trailing-'/' question for Gandalf concerns schema `$defs/path`, that is RepoPath and Anchor.path. The pr:// grammar has already settled it for links.
  - Why it does not conflict with round-trip: §7.1 requires parse(format(a)) == a for every valid anchor. No validated anchor can have a trailing '/', because diff paths never do (the WI-02 parser rejects them). The CsCheck path generator also never emits one, so the property tests are unaffected.
  - Fix, part 1: reject an empty last segment in PrLink parsing. This is a one-line check before or after TakeSegment.
  - Fix, part 2: the PrLink constructor (and so Format) should refuse such an anchor too, because §7.1 says formatters MUST emit the grammar. The existing Leading_slash test already checks the constructor the same way.
  - Tests: keep `RepoPath.IsValid("a/") == true` (the schema pattern). Flip the PrLink assertions to rejection. Add a mutation-backed test for parse and the constructor.
  - Revision owner: under the lockout, not Samwise and not Legolas. Recommend Gandalf, who owns the schema and the trailing-'/' ruling. Otherwise Gimli, as part of WI-04's path consolidation, if the coordinator prefers.

Advisories (new, non-blocking):
1. The pre-scan reads the first top-level schemaVersion. Take a document whose schemaVersion keys are "2.0" and then "1.0": it reports INV-VER-1, not a duplicate property. The README does not define duplicate keys, so this is a ruling for Gandalf, not a defect.
2. Only the Invalid-shape JsonException carries an "(INV-SCHEMA)" tag in its message. Other deserialisation failures carry no code. WI-10 should map exception types to codes, not parse messages.
3. These round-1 advisories are still open: the LF writer option is not checked by CI, and the U+FEFF BOM literal is still invisible in StripBom.

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's round-3 APPROVE on Gandalf's 7f83314 below; W3-R3 is cleared. Advisory 1 (duplicate schemaVersion keys) is ruled in Gandalf's schema rulings for WI-04 below.

Supersedes Elrond's WI-03 REJECT (75c91f0) above.

### 2026-12-10: Schema rulings for WI-04: (1) $defs/path rejects a trailing '/' (fix to 1.0 in place, no version bump); (2) duplicate top-level schemaVersion keys report INV-SCHEMA only, never INV-VER-1. README and schema change goes on m0/schema-clarifications; code goes in WI-04

#### 2026-12-10T19-39-45: Schema rulings for WI-04: (1) $defs/path rejects a trailing '/' (fix to 1.0 in place, no version bump); (2) duplicate top-level schemaVersion keys report INV-SCHEMA only, never INV-VER-1. README and schema change goes on m0/schema-clarifications; code goes in WI-04.
**By:** gandalf
**What:** Schema rulings for WI-04: (1) $defs/path rejects a trailing '/' (fix to 1.0 in place, no version bump); (2) duplicate top-level schemaVersion keys report INV-SCHEMA only, never INV-VER-1. README and schema change goes on m0/schema-clarifications; code goes in WI-04.
**References:** elrond, gimli, samwise, legolas, docs/schema/README.md §1 §2 §7.1 §9.2 (ef6e299), docs/schema/prstory.v1.schema.json $defs/path, elrond WI-16 re-review of WI-03 14712bc (W3-R3, advisory 1), WI-03 7f83314, WI-04, WI-10
**Why:** Provenance: Gandalf, as schema owner, 2026-12-10. The coordinator asked for these rulings after Elrond's WI-03 re-review raised them (D1's trailing-'/' item and advisory 1). They are not the user's words.

##### Ruling 1: `$defs/path` rejects a trailing '/'

**Decision:** Yes. A path that ends in '/' is invalid under schema `$defs/path`. It reports INV-SCHEMA. Add the lookahead `(?!.*/$)` to the pattern, and change the description to "no empty segments (including a trailing '/')".

**Why:**
- The description already says "no empty ... segments", and a trailing '/' creates an empty last segment. The pattern contradicts its own description, so this fixes a defect. It does not tighten the contract.
- §2 defines a path as the file path from the diff header. Git never writes a file path with a trailing '/', and the WI-02 parser already rejects one. The schema is the only layer that disagrees.
- The pr:// grammar (§7.1, `segment = 1*(...)`) rejects it, and WI-03 7f83314 now enforces that. If the schema accepted "a/", there would be a valid anchor with no valid link, which breaks the requirement that parse(format(a)) == a for every valid anchor.

**Versioning:** fix `1.0` in place, with no schemaVersion change. §1 says a MINOR change may only loosen a constraint. But 1.0 has not been released and no documents exist outside the repo. Because the change matches the documented intent, it is a correction. If a release had already happened, this would need a MAJOR bump.

**Trade-off:** a hand-written document with "dir/" now fails INV-SCHEMA where it used to pass. That is acceptable, because no anchor can address a directory.

**Where it goes:**
- The README §2 Path bullet and the schema pattern change go on branch m0/schema-clarifications, as the next commit after ef6e299, owned by Gandalf. Elrond re-reviews it, and the reference vectors are re-checked with the independent jsonschema script.
- WI-04 (Gimli) then changes `RepoPath.IsValid("a/")` to false. That flips `RepoPathTests.Trailing_slash_is_accepted_as_the_schema_pattern_allows` to rejection. After that change, PrLink's explicit trailing-'/' checks are redundant but harmless, and WI-04 may keep them.
- WI-10 (Samwise) adds an INV-SCHEMA corpus case for a path that ends in '/'.
- Until the README lands, `RepoPath` stays as it is (accepts).

##### Ruling 2: duplicate top-level `schemaVersion` keys

**Decision:** a document with a duplicate member name in any object, including the root, is malformed and reports INV-SCHEMA (stage 2). It never reports INV-VER-1. If the root has more than one `schemaVersion` member, stage 1 treats the version as unusable (the same as absent or wrong-form) and reports nothing. This holds whatever the values are: "2.0" followed by "1.0" reports INV-SCHEMA, and so does "1.0" twice.

**Why:**
- RFC 8259 leaves duplicate names undefined. Different parsers keep the first value or the last, which is a parser-differential risk: one tool reads 2.0 and another reads 1.0. No reader should pick a version from an ambiguous document.
- This matches the existing rule that a version stage 1 cannot use is silent in stage 1 and surfaces in stage 2.

**Trade-off:** a document that really is 2.0 but has a duplicated key loses the "upgrade the tool" hint. That is acceptable, because the document is malformed anyway.

**Implementation note:** JSON Schema libraries usually parse with last-wins and will not see duplicates. The WI-04 validator must detect duplicate names in its own JSON load, for example with a strict reader, before the schema check. The WI-03 reader currently reads the first top-level schemaVersion in its pre-scan. It should share WI-04's stage-1 function, or count schemaVersion members and stay silent when there are two or more. The existing System.Text.Json duplicate-property rejection then reports the error.

**Where it goes:**
- The README change goes on m0/schema-clarifications, in the same commit as Ruling 1:
  - §9.2 stage 1: add "appears more than once" to the silent cases.
  - §9.2 stage 2: say that duplicate member names are INV-SCHEMA.
- The validator code and the reader pre-scan alignment go in WI-04 (Gimli). This is not a blocker for merging WI-03: it is a follow-up that WI-04 carries because it owns stage 1.
- WI-10 (Samwise) adds corpus cases for "2.0" then "1.0", and for a duplicate non-version key.

### 2026-12-10: WI-15 sign-off for WI-05 (gh wrapper + config loader, Gimli, 635fab8): BLOCK, 1 required change (B1: fixtures/.prtool check is by spelling, bypassable via APFS Unicode folding). Gimli decision items 1-5, 7 CONFIRMED, item 6 partly REJECTED. Gates green

#### 2026-12-10T19-41-24: WI-15 sign-off for WI-05 (gh wrapper + config loader, Gimli, 635fab8): BLOCK, 1 required change (B1: fixtures/.prtool check is by spelling, bypassable via APFS Unicode folding). Gimli decision items 1-5, 7 CONFIRMED, item 6 partly REJECTED. Gates green.
**By:** faramir
**What:** WI-15 sign-off for WI-05 (gh wrapper + config loader, Gimli, 635fab8): BLOCK, 1 required change (B1: fixtures/.prtool check is by spelling, bypassable via APFS Unicode folding). Gimli decision items 1-5, 7 CONFIRMED, item 6 partly REJECTED. Gates green.
**References:** gimli, elrond, gandalf, galadriel, docs/M0-plan.md WI-05, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1, docs/security/threat-model.md T-CR-1 T-CR-2 T-CR-3 T-CR-4 T-CR-8, gimli decision 706bcea7
**Why:** Verdict: BLOCK (WI-15, WI-05, branch m0/wi-05-gh-config, commit 635fab8 on c001bc1). One required change. Reviewed in an isolated git-archive copy.

Gates (scratch copy): restore --locked-mode OK; build -c Release -warnaserror 0 warnings; dotnet test 495 total, 480 passed, 15 skipped (pre-existing architecture rules for absent projects), 0 failed. gitleaks 8.30.1 installed via eng/gitleaks.sh (checksum verified), history scan 15 commits: no leaks.

B1 (REQUIRED). WHAT: the fixtures/.prtool refusal compares path strings with OrdinalIgnoreCase. That is not the filesystem's name equivalence. On APFS (case-insensitive) "ﬁxtures" (fi ligature) and "fixtureſ" (long s) open the real fixtures/ directory. Demonstrated end to end with the built CLI: `prtool check --config <dir>/ﬁxtures/raw/prtool.local.json` (0600 file in 0700 dirs) loads a file that physically lives in fixtures/raw/ and prints allowedRepositories=[attacker-org/exfil]; same with fixtureſ, and via a directory symlink whose target uses the folded spelling (ResolveDirectory keeps the link's spelling). The printed "resolved" path is also the folded spelling, not the real path, so the T-CR-8 visibility line misleads. Windows 8.3 short names (FIXTUR~1) are the same class. WHY: ADR-0001 §2.1 and T-CR-8 require refusing a path with a fixtures or .prtool directory "anywhere in its fully resolved form"; Gimli decision item 6 claims this is closed on every OS. It is a known gap against the ADR and the threat model. HOW: after the O_NOFOLLOW open, take the canonical path from the handle and run the forbidden-component check on it, and print/return that path: macOS fcntl(fd, F_GETPATH=50) (verified here: returns /…/fixtures/raw/prtool.local.json for every folded spelling), Linux readlink /proc/self/fd/<fd>, Windows GetFinalPathNameByHandleW (long names). Fail closed if the call fails. Keep the pre-open string check for early messages. Tests: macOS-only cases for ﬁxtures, fixtureſ and a folded-target directory link, each exit 2 with no gh process; Windows 8.3 case skipped when short names are disabled.

Gimli decision 706bcea7, rulings:
1 CONFIRM. `prtool check [owner/repo#n]`, exit 0/2/3; config line printed before the first gh call; exit 3 reused by WI-07.
2 CONFIRM. Absolute PATH entries only; ProcessRunner refuses a bare name. Verified: PATH=.:/nonexistent with a gh in the current directory reports "gh was not found". WI-07 git must use the same resolver.
3 CONFIRM. Child env pins GH_HOST=github.com, removes GH_REPO/GH_DEBUG/DEBUG/GH_FORCE_TTY/CLICOLOR_FORCE, never touches token variables. A GHE user needs a new decision.
4 CONFIRM. Positive grammar. Probed 48 argument lists (dot segments, %2e/%2f, backslashes, '#', '?'-smuggled '..', //host, absolute URL, --hostname, -X/--method=POST/-XPOST, duplicate -X, lowercase get, -f/-F/--field/--input/-H, --cache/--verbose, '--', HOST/owner/repo and URL in --repo or positional, second -R, --jq/--web, full-width digit, pr merge/comment, auth token/--show-token, auth status --hostname evil.com, graphql, extension exec, upper-case API). Only legitimate read-only shapes pass. gh 2.105 with a fake git on PATH and core.fsmonitor trap in the current directory: no git invocation for any allowlisted shape.
5 CONFIRM. Matches ADR §2.1 "a command checks only the keys it needs"; structural errors fail for every command.
6 PARTLY REJECT. Sticky-bit refusal, 64 KiB cap, O_NOFOLLOW|O_CLOEXEC|O_NONBLOCK, mode on the handle, hash-equals-parse: CONFIRM (Linux constants checked against asm-generic and arm64 headers: correct). "Case-insensitive match closes the fixtures/.prtool route on every OS": REJECT, see B1.
7 CONFIRM with condition. Canary run with a fake gh writing a runtime-generated ghp_ token, a bearer value, a short token= value and an ANSI-wrapped value: all redacted in the exception line and in the --version line; auth status output discarded. When WI-R1 replaces InterimStderrRedactor, StderrRedactionTests must run unchanged against the replacement (contract tests), and withhold-on-fault and one bounded line must be kept.
PLAN conflict: CONFIRM. T-CR-1 and WI-05 win; prtool never reads the token. PLAN owner amends §3/§8 (same as Elrond WI-00 A3).

Residuals: ACCEPT Windows path-based link check before open (B1's GetFinalPathNameByHandle check on the opened handle narrows it); ACCEPT immediate-parent-only check for M0 (see A4); ACCEPT GH_TOKEN inherited into gh's environment (prtool never reads, logs or places it on argv; the environment is never logged); ACCEPT InterimStderrRedactor until WI-R1 under the item 7 condition; ACCEPT Linux open constants on condition that the first Ubuntu CI run is green with The_open_itself_refuses_a_symbolic_link_without_the_earlier_checks executed, not skipped.

Advisories (non-blocking):
A1 Set ProcessStartInfo.WorkingDirectory to a fixed neutral directory instead of inheriting the current directory (defense in depth; not exploitable with gh 2.105; mandatory for the WI-07 git wrapper).
A2 ExecutableResolver: skip candidates that are not regular executable files and continue searching; optionally refuse a gh, or its directory, that is group/other-writable.
A3 A hard link from a safe directory to a file inside fixtures/ loads (verified). Refuse st_nlink > 1 from fstat. Same-user only.
A4 Extend the writable check to every ancestor (OpenSSH StrictModes), refusing group/other-writable without sticky.
A5 Require a regular file (S_ISREG) on the handle rather than relying on a read failure for FIFOs and devices.
A6 Strip ESC sequences before redaction (ANSI remnants survive; NO_COLOR makes this unlikely). Move test fakes to the shared FakeSecretFactory when available.

Re-review scope: B1 only, plus the Ubuntu CI condition.

### 2026-12-10: WI-03 round 3 (Gandalf 7f83314): APPROVE. W3-R3 cleared, no required changes

#### 2026-12-10T19-41-38: WI-03 round 3 (Gandalf 7f83314): APPROVE. W3-R3 cleared, no required changes.
**By:** Elrond
**What:** WI-03 round 3 (Gandalf 7f83314): APPROVE. W3-R3 cleared, no required changes.
**References:** WI-03, W3-R3, gandalf, 89a80e4e
**Why:** Scope: git diff 14712bc 7f83314 touches only src/PrTooling.Core/Links/PrLink.cs (+13 -3) and tests/PrTooling.Core.Tests/Model/RepoPathTests.cs (+27 -4).

W3-R3 (empty trailing pr:// path segment): CLEARED. DecodePath rejects an encoded path ending in '/'. CheckAnchor rejects an anchor path ending in '/', so the constructor, PrLink.For and the static Format all refuse it. The "known gap" doc comment is replaced. Properties are get-only, so a with-expression cannot bypass the constructor.

My own mutations, in a scratch clone, Core.Tests with 331 tests:
- M1, parse check off (opaque `&& encoded.Length < 0`): 5 fail, all Trailing_slash_is_rejected_in_a_pr_link.
- M2, constructor check off: 2 fail, both Trailing_slash_anchor_is_refused_by_the_pr_link_constructor.
- M3, both off (the original W3-R3 state): 7 fail.
These match Gandalf's report. The parse rows cover the path alone, a nested path, ?side, #L and ?side#L-L.

Gates on 7f83314 in a fresh --no-local clone:
- restore --locked-mode: 0
- build -warnaserror: 0 warnings, 0 errors
- full test: 490 total, 475 passed, 15 skipped, 0 failed
- dotnet format --verify-no-changes: 0
- gitleaks 8.30.1 over the full history (15 commits): no leaks

Earlier verdicts (W3-R1, W3-R2, D1, D2, the version gate): unaffected by this diff.

Out of scope, not WI-03 requirements: RepoPath.IsValid("a/") stays true pending the schema $defs/path ruling (89a80e4e). The pinning test Trailing_slash_is_accepted_as_the_schema_pattern_allows must change with that ruling under WI-04/WI-10.

Advisory (new, non-blocking): with only the parse check removed, TryParse throws ArgumentException from the constructor instead of returning false. The constructor check is therefore a second line of defence that changes the failure mode, not the accept/reject outcome. That is acceptable, but a TryParse contract test asserting "never throws" over the CsCheck path generator would make the layering explicit.

Supersedes Elrond's WI-03 REJECTs (75c91f0 and 14712bc) above.

### 2026-12-10: WI-16 review of WI-05 gh wrapper + config loader (Gimli, 635fab8 on m0/wi-05-gh-config): REJECT, 3 test-only required changes (W5-R1 process kill untested, W5-R2 redactor prefix/label rules masked, W5-R3 given-path fixtures check untested)

#### 2026-12-10T19-45-28: WI-16 review of WI-05 gh wrapper + config loader (Gimli, 635fab8 on m0/wi-05-gh-config): REJECT, 3 test-only required changes (W5-R1 process kill untested, W5-R2 redactor prefix/label rules masked, W5-R3 given-path fixtures check untested)
**By:** elrond
**What:** WI-16 review of WI-05 gh wrapper + config loader (Gimli, 635fab8 on m0/wi-05-gh-config): REJECT, 3 test-only required changes (W5-R1 process kill untested, W5-R2 redactor prefix/label rules masked, W5-R3 given-path fixtures check untested)
**References:** gimli, faramir, gandalf, docs/M0-plan.md WI-05, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1 §4, docs/security/threat-model.md T-CR-1 T-CR-3 T-CR-8, decision 706bcea7 (gimli WI-05 implementation choices)
**Why:** Verdict: REJECT (WI-16, WI-05, commit 635fab8, base c001bc1). Required changes are test-only; production code is correct as far as reviewed. Faramir's security sign-off (WI-05 (d)) is separate and still pending.

Gates (scratch clone): restore --locked-mode OK; build -c Release -warnaserror 0 warnings / 0 errors; test 495 total, 480 passed, 15 skipped, 0 failed (GitHub.Tests 233, Cli.Tests 116); dotnet format --verify-no-changes OK; eng/check-fixtures-paths.sh OK; gitleaks history: no leaks. Leak sweep of the diff: synthetic example-org/example.net values only; author is a noreply address.

Architecture: ADR-0001 §4 holds (GitHub references only Core and Redaction; Architecture.Tests green). The loader lives in Cli; GitHub takes GhOptions and PATH from the host and reads no config. Advisory A1 (WI-00) is adopted: CliConfiguration makes a relative --config absolute against the host's current directory before calling the loader, and the loader has no cwd input. Mutations C41/C42 fail the test for it.

Acceptance mapping:
(a) not installed: GhClientTests.Gh_not_installed*, Gh_that_cannot_be_started*, CheckCommandTests.Gh_missing_from_path_exits_3. Not authenticated: GhClientTests.Not_authenticated*, CheckCommandTests.Gh_not_authenticated_exits_3. Timeout: GhClientTests.Timeout_is_reported_as_timed_out, Timeouts_come_from_the_options, ProcessRunnerTests timeout. Non-zero exit: GhClientTests.Non_zero_exit*. Pagination: Pagination_*. Forbidden verbs and flags: the ForbiddenCommands theory, run against both the policy and the client.
(b) StderrRedactionTests. Gap: W5-R2.
(c) GhTelemetryTests. An extra tag (G48), a missing duration (G49) or a missing exit code (G55) each fail.
(d) Faramir: pending.
(e) LocalConfigLoaderTests, ConfigFileCheckTests, CheckCommandTests and PlantedConfigTests cover every bullet. Gap: W5-R3.

Mutation run: 104 mutants. Killed: every policy clause in Gimli's decision item 4 (explicit GET, other methods, -f/--input/-H/--hostname/--jq, graphql, absolute URL, '..' segments, number-only PR, auth status host, repo allowlist, case-insensitive repo), PATH-only resolution, the absolute-path runner, the timeout, the output bound, every child-environment entry, the redactor applied to stderr and to the version line, O_NOFOLLOW (macOS), the parent-directory check including the sticky bit, the file mode (group and other), case-insensitive fixtures/.prtool, the resolved-path check, the 64 KiB cap, unknown/duplicate/llm keys, key scoping both ways, the placeholders (both keys, case-insensitive), CWD resolution (in the loader and in the Cli: planted tests fail), the visibility line (order, sha, keys), and exit codes 2/3. Survivors were each proved reachable with a throwaway probe test: the probe passes on the original code and fails on the mutant.

Required:
W5-R1. Process kill is untested. Removing process.Kill entirely (G35), or entireProcessTree:false (G34), passes all 233 tests; ProcessRunnerTests.A_process_past_its_timeout_is_killed asserts only the outcome and the elapsed time. Add tests that record the child pid (sh -c 'echo $$ > f; exec sleep 30') and a grandchild pid (sh -c 'sleep 30 & echo $! > f; wait'), and assert both are gone after a timeout, and after caller cancellation.
W5-R2. The interim redactor's token-prefix rule (G60) and credential-label rule (G61) are masked by the 20+ char token-shaped rule; every current input is caught by the latter. Decision 706bcea7 item 7 records all three rules. Add inputs only each rule catches: "ghp_" + 36 letters with no digit (a valid token body; about 0.2% of real tokens have no digit), and a short labelled value ("password=hunter2", "Authorization: Bearer abc").
W5-R3. The fixtures/.prtool check on the GIVEN path (decision item 6: "on both the given and the link-resolved path") has no defending test. Deleting RefuseForbiddenDirectory(fullPath, directory) passes (C08), because every current case also has fixtures in the resolved path. Add: a directory symlink named fixtures (and .prtool) that points to a safe directory, with --config through it. It must be refused.

CWD tests: safe. MTP runs each test assembly as its own process (process CWD is per process). Within Cli.Tests, the [CollectionDefinition(DisableParallelization = true)] collection runs after all parallel collections, serially. InDirectoryAsync restores the CWD in finally, and the temp tree is disposed after the restore. No other test reads the process CWD.

Linux O_NOFOLLOW: correct. Kernel include/uapi/asm-generic/fcntl.h: O_NONBLOCK (1<<11)=0x800, O_NOFOLLOW (1<<17)=0x20000, O_CLOEXEC (1<<19)=0x80000. x86/x64 have no arch override (arch/x86/include/uapi/asm/fcntl.h does not exist; they use asm-generic). arch/arm64/include/uapi/asm/fcntl.h and arch/arm/include/uapi/asm/fcntl.h: O_NOFOLLOW (1<<15)=0x8000. ELOOP 40 (asm-generic/errno.h). macOS, checked against the local SDK headers: O_NONBLOCK 0x4, O_NOFOLLOW 0x100, O_CLOEXEC 0x1000000, ELOOP 62, ENOENT 2. DllImport("libc") is mapped by the runtime to the platform libc.

Advisories:
A1. The pagination fake uses newline-separated pages, but real gh REST --paginate writes pages back-to-back ("][", the quirk that led gh to add --slurp). A probe confirmed that Utf8JsonReader with AllowMultipleValues accepts it; add that shape to Pagination_concatenates_every_page_in_order.
A2. Unrecorded guards with no defending test: '.' segments (G10; the decision says '..' only), MaxArguments (G18), MaxArgumentLength (G19), the --json field pattern (G21), and stdin close (G36). Test them, or record them as defence in depth.
A3. The pre-open link/reparse check (C11) is equivalent on Unix, because O_NOFOLLOW is authoritative, but it is the only link control on Windows. All link tests skip on Windows and CI is ubuntu-only. This is Faramir's T-CR-8 residual; worth noting.
A4. CI never runs the Linux arm64 flag branch. The values are verified above.
A5. If gh exits while a grandchild still holds stdout, the read waits until the timeout, and the tree kill cannot reach the reparented orphan. Edge case.
A6. The --config help text says "Never read from the current directory", but a relative --config is resolved against it. Reword it: the DEFAULT is never the current directory.
A7. Carried over: the PLAN §3/§8 "gh auth token" wording conflicts with T-CR-1 (Gimli flagged it). The PLAN owner should amend it.

Lockout: per the reviewer protocol, the revision goes to someone other than the original author unless the coordinator rules otherwise.

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction

### 2026-12-10T20-25-58: Review of 476c610 (redaction-spec amendment for WI-R1 rework): APPROVE, no required changes; advisories E1-E5
**By:** elrond
**What:** Review of 476c610 (redaction-spec amendment for WI-R1 rework): APPROVE, no required changes; advisories E1-E5
**References:** faramir, galadriel, gimli, samwise, WI-R1, WI-07s, WI-R2, docs/security/redaction-spec.md, m0/wi-r1-redaction 476c610
**Why:** Verdict: APPROVE for 476c610 on m0/wi-r1-redaction (parent e12ffdd). `git diff e12ffdd 476c610 --stat` shows only docs/security/redaction-spec.md (+12/-7). No test reads the spec file, so a docs-only change cannot move any gate.

I checked each claimed rule against the code at e12ffdd and a named test:
- §2 closed set: RedactionCategories.All (16 entries) feeds Placeholder.Pattern, and that pattern drives idempotence (Filter.existing), §3.7 (Allowlists.PlaceholderValue), line-context masking (MaskPlaceholders) and the §3.9 cap (LengthWithoutPlaceholders). Tests: B3a_the_category_set_is_every_category_constant, B3a_an_access_key_id_in_the_category_field_is_redacted, B3a_an_unknown_category_name_does_not_mask_line_context, R1_a_placeholder_shape_outside_the_category_set_counts_towards_the_cap.
- §2 idempotence: in Filter, spans wholly inside existing placeholders are dropped and the parts outside them go through Consider separately. The pem.inline span is kept whole, and the id is not checked. Tests: B3b_a_span_wholly_inside_placeholders_is_dropped, B3b_parts_on_both_sides_of_a_placeholder_are_redacted_separately, Inline_key_overlapping_an_existing_placeholder_is_still_redacted_and_stays_stable.
- §2 marker and header shapes: DiffLayout.NoNewlineMarker uses exact equality. A non-marker `\` line makes TryBodyLine return false, so the hunk ends and the rest is Plain. Headers are recognised only in State.FileHeader. PathHeaderPrefixes and the StructuralHeader / BinaryDataHeader regexes match the spec's shapes exactly. Tests: B4_only_the_exact_no_newline_marker_is_left_unscanned, B4_a_backslash_line_inside_a_hunk_is_scanned, B4_a_header_line_without_its_structural_shape_is_scanned, B4_structural_header_lines_are_headers, B4_path_bearing_header_lines_stay_unscanned.
- §3.1: UnclosedBegin implements the closed/unclosed rule (each BEGIN consumes the next END). The escaped `\n` after an unclosed BEGIN gives first = k+1. The block id is computed over lines k..last. An END line re-opens a block through EndOfEndMarker. The 200-line cap and the view boundary are handled in FindBlockEnd. Tests: B1_csharp_concatenated_key_in_a_{file,diff}_..., B1_wrapped_json_key_in_a_{file,diff}_..., B1_a_second_escaped_key_opened_on_the_end_line_of_the_first_is_also_a_block, Case03_escaped_key_without_end_marker_*.
- §3.7: Allowlists uses Placeholder.Pattern. Test: B3a_a_value_shaped_like_a_placeholder_with_an_unknown_category_is_not_allowlisted.
- §3.8: Classify fails closed when content is null. ApplyExclusions excludes a pem-like entry unless IsCleared covers every pem-like path, and still excludes it if a BEGIN is found in Body, HunkHeader or Plain lines from ScanStart (so the `@@` context counts). Extension sets use OrdinalIgnoreCase; I confirmed ſ, the Kelvin sign and ı do not fold, so the match is effectively ASCII. Tests: B2_* (4 tests), Case29_negative_cleared_pem_..., and FileExclusionTests InlineData "certs/SERVER.PEM".

No earlier rule is weakened. §2 idempotence, §3.7, the marker and the index line are stricter, and §3.8 now excludes by default. The newly named unscanned path headers (rename/copy/Binary files) carry only paths, which the already-unscanned `diff --git` line also carries. The §3.1 out-of-scope list records limits the original BEGIN-anchored rule and the uppercase regex never covered. §8 is still consistent: test 29 (a private-key .pem is excluded), test 31 (idempotence) and test 34 (the §2 grammar) all hold under the amendments. Keeping 1.0.0 is consistent with the stated pre-implementation precedent, and RedactionPolicy.RedactionPolicyVersion is "1.0.0", so the spec matches the code. Public-repo hygiene: clean (no personal data, hosts or secret shapes in the diff).

Advisories (none blocking):
- E1: the §4 versioning rule ("bump minor for any ... allowlist change") has no pre-merge carve-out; only the Status line records it. Add one sentence to §4 so the closed-set §3.7 change does not read as a missed bump.
- E2: in §2, "Inside a hunk it also ends the hunk" has an ambiguous "it". It means a non-marker `\` line. The exact marker does not end a hunk (the code stays InHunk, and git emits mid-hunk markers). Suggested rewording: "Inside a hunk such a line also ends the hunk".
- E3: §2 could state that each part outside a placeholder is still subject to the §3.7 value allowlists (Consider applies them per part).
- E4: the ordinal ClearedPaths comparer is a caller obligation and the redactor does not enforce it (Faramir A9 already tracks this; carry it into WI-07s).
- E5: optionally add B1-B4 rows to the §8 table so the spec's test list names the regression cases that already exist.

### 2026-12-10T20-26-06: WI-16 re-review of WI-05 (Legolas successor, edfc852 on m0/wi-05-gh-config): APPROVE for W5-R1/R2/R3 and A6, no required changes
**By:** elrond
**What:** WI-16 re-review of WI-05 (Legolas successor, edfc852 on m0/wi-05-gh-config): APPROVE for W5-R1/R2/R3 and A6, no required changes
**References:** legolas, gimli, faramir, docs/M0-plan.md WI-05, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1, prior verdict: WI-16 review of WI-05 (635fab8) REJECT W5-R1..R3
**Why:** Verdict: APPROVE (WI-16 re-review, WI-05, edfc852 on 635fab8). Scope: W5-R1, W5-R2, W5-R3, A6. Faramir's B1 (RealPath) sign-off is separate; I did not review the F_GETPATH/arm64 variadic ABI or the Windows path code for correctness, only that they don't regress my earlier mutants.

Scope (git diff 635fab8 edfc852 --stat): 5 files, +542/-4. CliApp.cs (help text), SecureConfigFile.cs (RealPath, the B1 fix), RealPathTests.cs (new), ProcessRunnerTests.cs, StderrRedactionTests.cs. No out-of-scope files. Author is a noreply address.

Gates (fresh scratch clone at edfc852): restore --locked-mode OK; build -c Release -warnaserror 0/0; test 513 total, 497 passed, 16 skipped, 0 failed (about 6 s wall); dotnet format --verify-no-changes OK; eng/check-fixtures-paths.sh OK; gitleaks 8.30.1 history (18 commits): no leaks.

Mutations, re-run independently (tests failed per mutant):
- R1a process.Kill removed (G35): 4 killed (both scripts, both paths).
- R1b entireProcessTree:false (G34): 2 killed (the grandchild script on timeout and on cancellation).
- R1c, a new mutant, kills only on timeout: 2 killed (cancellation tests). R1d kills only on caller cancel: 2 killed (timeout tests).
- R2a token-prefix rule removed (G60): 1 killed (digitless ghp_). R2b credential-label rule removed (G61): 2 killed (password=, Bearer). R2c token-shaped rule removed (G62): 1 killed.
- R3 given-path check removed (C08): 2 killed (fixtures and .prtool link names). Removing both C07 and C08 also fails 2.
W5-R1, W5-R2 and W5-R3 are cleared. A6 is cleared: the help now says the default never comes from the CWD or an environment variable, and that a relative --config resolves against the CWD.

R1 robustness on CI (ubuntu-latest host, not a container, 15-minute job cap):
- Cannot hang. The runner is bounded by WaitAsync(30s), AssertGone by 10 s, and WaitForPid by 10 s, so the worst case is about 40 s per test with no infinite waits.
- Sleepers write to /dev/null, so a surviving process cannot hold the runner's pipes open. The no-kill mutant fails fast instead of hanging.
- The finally block SIGKILLs the recorded pid only while it is alive. In the grandchild case, killing the sleeper ends the sh `wait`, so a mutant or failure leaks nothing.
- Zombies are handled on Linux through /proc/<pid>/stat. kill(pid,0) EPERM is treated as alive, which can give a false fail but never a false pass.
- Pid reuse within the 10 s window is negligible (Linux pid_max is 4194304), and it could only cause a false fail.
- The timeout test needs sh to write its pid within the 2 s runner timeout. On a pathologically slow runner it would fail with "never wrote its pid", not hang. That is acceptable.

Regression sample: 30 of my original 104 mutants, re-run on edfc852. 28 are killed, the same as at 635fab8: C01-C06, C10, C12-C14, C23, C25, C32, C41, C42, C51, C53, C60, G01, G06, G14, G20, G31-G33, G37, G45, G50, G51. Two that were killed at 635fab8 (re-confirmed today on the old clone) now survive: C07 (the pre-open resolved-path fixtures check) and C09 (ResolveDirectory replaced by the given directory). This is layering, not a gap. The new post-open RealPath check runs on the handle's real path, so it subsumes the pre-open resolved-path check, and the returned or printed path now comes from the handle. Removing C07 together with the RealPath check fails 6 tests.

Advisories (non-blocking, new):
B-A1. C07 and C09 now have no independent defending test. Record the pre-open resolved-path check as an early-message, defence-in-depth layer (the file is opened, but nothing is read, before the real-path refusal). Or add a test that pins the pre-open refusal message or path for a link into fixtures.
B-A2. PidFile.KillIfAlive sends SIGKILL to whatever process currently holds the recorded pid. Consider checking /proc/<pid>/cmdline (Linux) for "sleep" before killing, so a reused pid can never be hit, however unlikely.
B-A3. The R1 tests depend on the 2 s runner timeout being longer than sh start-up plus the pid write. If CI flakes, raise it to 5 s (the cost is 3 s per test, 4 tests).
Earlier advisories A1-A5 and A7 from the 635fab8 verdict are unchanged and out of scope here.

### 2026-12-10T20-24-20: WI-16 re-review of WI-14 (Samwise successor, 363c929 on 8616ee5): APPROVE, W14-R1 and W14-R2 cleared, no required changes
**By:** elrond
**What:** WI-16 re-review of WI-14 (Samwise successor, 363c929 on 8616ee5): APPROVE, W14-R1 and W14-R2 cleared, no required changes
**References:** samwise, faramir, gandalf, gimli, fact-checker, docs/security/snapshot-field-allowlist.md, tests/PrTooling.Architecture.Tests/SnapshotFieldAllowlistDocTests.cs, docs/M0-plan.md WI-07s
**Why:** Scope: `git diff 8616ee5 363c929 --stat` shows 2 files: docs/security/snapshot-field-allowlist.md (+8/-1) and SnapshotFieldAllowlistDocTests.cs (+70/-7). Nothing outside W14-R1/R2 and A3.

Gates (scratch clone at 363c929, `command dotnet`): restore --locked-mode OK; build -c Release -warnaserror 0 warnings, 0 errors; tests 176 total, 161 passed, 15 skipped, 0 failed; format --verify-no-changes rc=0; fixtures path check OK; gitleaks 8.30.1 history (20 commits): no leaks.

W14-R1 cleared. The header now reads "rule 5 in WI-07s". A new paragraph assigns rule 5 to WI-07s, which applies it before write and reuses its own scan results, so finding ids equal placeholder ids. It names both dependencies (the WI-R2 EMAIL detector and the WI-07s key provider) and says WI-06/07 do not replace text. This is consistent with Gandalf's fba4ff3 (the WI-07s rule 5 deliverable, acceptance (e) and the rescoped WI-06 (d)), which is under separate review.

W14-R2 cleared. I ran 33 doc mutants through the test executable. All 5 original survivors now fail: merged_by.name, requested_reviewers[].name, head.user.location, a non-backticked row, and pr.json naming the issue-comments endpoint. So does each row-format variant (leading space, 3 columns, no trailing pipe, renamed header). So do the user-object and nesting mutants: assignee.name, assignees[].location, head.repo.owner.name, dismissed_by.company, sender.bio, user[].name, whole `user`, whole `requested_reviewers[]`, and user.login.x. Controls pass: merged_by.login, head.user.type, and a `:---:` separator.

Git-identity exception: it is sound and does not open a hole. In the GitHub commit object, commit.author and commit.committer hold name, email and date. Only date is legitimate, and the doc keeps exactly commit.author.date and commit.committer.date for the WI-06 post-review rule. These fail: commit.author.name and commit.committer.name (two tests each), commit.author.login, commit.author.type, commit.author.date_x, whole commit.author, commit.committer.location, top-level author.date, and the nested commit.tree.author.name. Email is also blocked separately by the email-substring rule. The exception is stricter than the general user-object rule, never looser.

A5 confirmed: this is a mechanical keep-both conflict. Both main's working-tree agents/faramir/history.md and the branch copy are pure appends at the end of the file. Each one's first 40 lines are byte-identical to c001bc1. git merge-file gives one conflict hunk: main's 4 WI-15/WI-R1/WI-05 blocks against the branch's 1 WI-14 block. Resolve by keeping both blocks in date order. 363c929 does not touch that file.

ADVISORIES (new, non-blocking)
N1: Only lines starting with '|' are checked. A path written as a bullet ("- `x`") inside a file section is skipped silently. That is harmless unless WI-06 (h) parses the doc differently. WI-06 should reuse this parser or the same row rule.
N2: Once fba4ff3 lands, rule 5's wording "WI-06 acceptance (d) requires no email anywhere under `author-visible/`" no longer matches the rescoped (d), which now says JSON files and the manifest only. Faramir or Gandalf should align the one line (old A2).
Still open from round 1: A1 (F-1/F-2, carried by fba4ff3), A4 (WI-R1 wiring and the "empty until delivered" pin test), A6 (Fact Checker recomputation of the two key hashes; the hash tests are unchanged in 363c929).

### 2026-12-10T20-19-18: WI-16 re-review of WI-R1 (Gimli e12ffdd on m0/wi-r1-redaction): APPROVE, no required changes. R1-R6 cleared
**By:** elrond
**What:** WI-16 re-review of WI-R1 (Gimli e12ffdd on m0/wi-r1-redaction): APPROVE, no required changes. R1-R6 cleared
**References:** gimli, galadriel, faramir, samwise, WI-R1, WI-14, WI-03, WI-07s, m0/wi-r1-redaction e12ffdd, m0/wi-14-security 8616ee5, m0/wi-03-core-types 7f83314
**Why:** Verdict: APPROVE. R1-R6 from my f4003c8 review are all cleared. I make no B1-B4 security judgement; Faramir is re-reviewing those in parallel.

Gates, run in a fresh clone of e12ffdd: locked restore OK; build -warnaserror gave 0 errors and 0 warnings; tests 419 total, 404 passed, 15 skipped, 0 failed (Redaction.Tests 259); format clean; fixtures path check OK; gitleaks 8.30.1 install checksum verified and history scan clean.

Mutations I repeated myself (33). Every one was killed by a named test:
- R1(a) line cap uses content.Length: EngineTests.R1_the_line_cap_does_not_count_existing_placeholders.
- R1(b) round bound disabled: R1_a_line_that_does_not_converge_within_the_round_bound_becomes_unscannable.
- R1(c) MaskPlaceholders removed: 2 PlaceholderTests.R1_*.
- Inline-PEM span cut at placeholders: PrivateKeyTests.Inline_key_overlapping_an_existing_placeholder...
- #33 no fixpoint (single pass): 4 tests, including Case31_committed_failing_seeds_are_idempotent(seed 5w3KQpEBNPV2). The committed seed does kill it.
- R2(i) no base view, (ii) head/base flush order swapped (both sites), (iii) plain runs merged, (iv) ---/+++ entry detection disabled: each killed by its R2_* test.
- R3(i) caller-excluded reason, (ii) binary patch data treated as headers, (iii) binary reason changed or binary not excluded, (iv) Classify order binary-before-extension: each killed.
- R4: filename check removed (8 cases), and each of pnpm-lock, package-lock, yarn.lock and .nupkg.metadata removed, the integrity word removed and an Ordinal comparer: each killed.
- R5: UNSCANNABLE Low->Medium, EXCLUDED_FILE Info->Low, Dispose zeroing removed, PolicyVersion init, ex.Message in the fault message, and the 20 MiB message text changed: each killed.
- R6 (<= to <) in Merge: R6_adjacent_spans_merge_into_one_placeholder.
- #70 Scan dropping UNSCANNABLE, non-redacted flags or EXCLUDED_FILE records: each killed by Scan_only_returns_every_record_kind_of_redact_mode.

Test seam: acceptable. Redactor(key, knownPublic, maxRounds) is internal, chains from the existing internal 2-arg seam, rejects maxRounds <= 0, and only adds UNSCANNABLE (fail-closed) when lowered. InternalsVisibleTo is still only PrTooling.Redaction.Tests (csproj). RedactedText.cs is unchanged in e12ffdd, so its construction rules and the tests that defend them are as they were at f4003c8.

Merges: git merge-tree with m0/wi-03-core-types (7f83314) and with m0/wi-14-security (8616ee5) are both clean. Directory.Packages.props is byte-identical to WI-03 (A1 closed). The merged tree with WI-14 builds -warnaserror and passes 433/0.

WI-14 plug-in: WI-14 adds KnownPublicValueHashes.Sha256 but does not rewire KnownPublicValues.DefaultSha256. Setting DefaultSha256 = KnownPublicValueHashes.Sha256 flips exactly one test, EngineTests.Built_in_known_public_set_is_empty_until_wi14_delivers_it, and nothing else. A scratch-only probe (not committed) confirmed that the documented Azurite account key then gives KNOWN_PUBLIC/Redacted=false through the default Redactor, both as AccountKey=...; and as a JSON value. The WI-R1 closure condition from my first review still stands: WI-R1 closes only once that wiring lands.

Advisories (new, non-blocking):
A8: no test pins Redactor's constructor surface. Making the 3-arg seam public survives the full suite, and the same is true of the 2-arg knownPublic seam from f4003c8. That seam is a fail-open lever if made public, because a caller could supply hashes that suppress redaction. Add a Redaction surface test: the only public constructor is Redactor(RedactionKey).
A9: when the WI-14 wiring lands, replace the empty-set sentinel with DefaultSha256.SetEquals(KnownPublicValueHashes.Sha256), so the engine and the hash list cannot drift apart.
Earlier advisories A2, A3, A4, A6 and A7 still stand. A1 is closed. A5 is addressed by the boundary table (not re-mutated by me).

### 2026-12-10T20-25-49: WI-16 review of plan and schema follow-ups (Gandalf, fba4ff3 on m0/plan-schema-followups): REJECT, 1 required change (PS-R1: $defs/path lookaheads use '.', which ECMA-262 does not match against U+2028/U+2029, so a conformant validator accepts "a<U+2028>/")
**By:** elrond
**What:** WI-16 review of plan and schema follow-ups (Gandalf, fba4ff3 on m0/plan-schema-followups): REJECT, 1 required change (PS-R1: $defs/path lookaheads use '.', which ECMA-262 does not match against U+2028/U+2029, so a conformant validator accepts "a<U+2028>/")
**References:** gandalf, faramir, galadriel, gimli, samwise, 89a80e4e, f82f8c76, docs/schema/prstory.v1.schema.json $defs/path, docs/schema/README.md §2 §9.2, docs/M0-plan.md WI-04 WI-06 WI-07 WI-07s WI-R2 WI-10
**Why:** Scope: git diff ef6e299 fba4ff3 (docs/schema/prstory.v1.schema.json, docs/schema/README.md §1 §2 §9.2, docs/M0-plan.md, gandalf history). Requirements: ruling 89a80e4e, Gandalf's routing decision (inbox f82f8c76), and my WI-14 review (W14-R1, A1, A2, A4).

Integration (scratch --no-local clone): main + m0/schema-clarifications + m0/wi-02-diff-parser + m0/wi-03-core-types + m0/wi-10-validator-cases + m0/plan-schema-followups merged with no conflicts. restore --locked-mode OK; build -c Release -warnaserror 0 warnings, 0 errors; full test 857 total, 0 failed. I then also merged m0/wi-05-gh-config, m0/wi-r1-redaction and m0/wi-14-security: no conflicts, build clean, 1485 total, 17 skipped, 0 failed. No approved branch has to absorb anything. SchemaConformanceTests checks structure and enums only, and never compiles the pattern. A scan of all 315 JSON files under fixtures/ and docs/ found no string whose accept/reject outcome changes under the new pattern, and no duplicate member names. So no WI-10 expected.json changes. RepoPathTests.Trailing_slash_is_accepted_as_the_schema_pattern_allows still passes because it is hardcoded. It contradicts the schema until WI-04 (i) flips it, as the ruling intends.

Examples: prstory.example.json and reviewstate.example.json both validate under ajv 8 (draft 2020-12, ECMA regex), with 0 errors.

REQUIRED
PS-R1 (schema plus a README check). JSON Schema mandates ECMA-262 regex, where '.' does not match the line terminators U+2028 and U+2029. Inside these lookaheads, '.*' therefore cannot cross a U+2028, so the lookahead fails to fire. Under ajv, "src/a<U+2028>/" is a valid anchor path, and so are "a<U+2028>//b" and "a<U+2028>/..". Python re and .NET Regex reject all three. Gandalf's independent check used Python, the wrong dialect for this. The result is a parser differential. It contradicts ruling 1 ("the schema is the only layer that disagrees"), the new README §2 sentence ("rejects ... empty segments (including a trailing '/'), '.' and '..' segments"), and the round-trip law (a schema-valid anchor with no pr:// link). U+2028 is legal in a git path after unquoting, and the character class does not exclude it.
Fix: replace '.*' with '[\s\S]*' in all three lookaheads: ^(?!/)(?![\s\S]*//)(?![\s\S]*/$)(?!([\s\S]*/)?\.{1,2}(/|$))[^\\\u0000-\u001f\u007f]+$
I checked this against ECMA (u and non-u), Python re and .NET Regex. Accepted: a, a/b.txt, .github/x, a<U+2028>b/c, ..a, a... Rejected: a/, a/b/, /, /a, a//b, ./a, a/.., a<U+2028>/, a<U+2028>//b, a<U+2028>/.., a<U+2029>/./b, <U+2028>/. No corpus or example file contains U+2028 or U+2029, so no outcome changes. This is the same 1.0 in-place correction the ruling already allows. Also add the U+2028 vectors to the independent check, and run it in an ECMA engine.

Everything else held:
- Ruling 1: the pattern, description and README §2 are present. ReviewState is covered via $id.
- Ruling 2: README §1 and §9.2 stage 1 are silent on more than one schemaVersion, whatever the values. Stage 2 reports a duplicate member in any object as INV-SCHEMA, detected in the validator's own load. §9.2 line 207 applies stages 1 and 2 to ReviewState too.
- Plan routing: WI-04 (i) to (iii) plus (e); WI-06 F-1 and (d) narrowed to match E1 (E1 confirmed on the wi-14 merge); WI-07 F-2 deliverable plus test; WI-07s rule 5 plus (e) (W14-R1 doc half met; Depends-on already includes WI-R2); WI-R2 RedactionCategories.All and known-public reachability, plus case 28; WI-10 three cases. Each item has exactly one owner. No contradiction with the threat model (T-EV-2 defers to WI-06) or with ADR-0001 §4.
- Hygiene: the diff leak grep was clean, and the author is a noreply address.

ADVISORIES
A1: WI-04 (iii) gives WI-07s the Redaction.DiffSide to Core Side mapping, but the WI-07s section does not mention it. Add one line there so an implementer reading only WI-07s sees it.
A2: F-1 has no acceptance criterion. Add to WI-06 (g): the manifest writes bodyEditedAfterReview null, and snapshot-manifest.v1.schema.json permits null.
A3: My WI-14 A4 wiring (DefaultSha256 = KnownPublicValueHashes.Sha256, and replacing EngineTests.Built_in_known_public_set_is_empty_until_wi14_delivers_it with a positive test) is implied by the WI-R2 case-28 acceptance but not named. Name it in WI-R2.
A4: snapshot-field-allowlist.md rule 5 (m0/wi-14-security) still justifies itself with "WI-06 acceptance (d) requires no email anywhere under author-visible/", which is stale against the narrowed (d). Faramir should align it in the WI-14 rework.
A5: The ruling said the schema and README commit would go on m0/schema-clarifications, but it is on a new branch cut from that tip. That is fine, and recorded in Gandalf's decision.

### 2026-12-10T20-15-12: WI-16 review of WI-14 (Faramir, 8616ee5): REJECT, 2 required changes (W14-R1 doc, W14-R2 test-only)
**By:** elrond
**What:** WI-16 review of WI-14 (Faramir, 8616ee5): REJECT, 2 required changes (W14-R1 doc, W14-R2 test-only)
**References:** faramir, gimli, gandalf, galadriel, fact-checker, docs/M0-plan.md WI-14, docs/security/snapshot-field-allowlist.md, docs/security/redaction-spec.md E1
**Why:** Scope: m0/wi-14-security 8616ee5 (base c001bc1). Requirements: M0-plan WI-14 (a)/(b), redaction-spec §2/§3.6/§3.7/E1, threat model, recorded decisions, Faramir's decision (inbox, WI-14 delivered).

Gates (scratch clone, real dotnet binary): restore --locked-mode OK; build -warnaserror 0 warnings, 0 errors; tests 174 total, 159 passed, 15 skipped, 0 failed; format --verify-no-changes OK; fixtures path check OK; gitleaks 8.30.1 over the full history: no leaks. git merge-tree with m0/wi-r1-redaction is clean. The merged tree builds and passes (284 total, 269 passed, 15 skipped). Leak grep of the diff found no names, hosts or benchmark references.

Mutations, doc tests (16): a forbidden email field, a wildcard, an 8th file, a dropped file, commit.verification.payload, html_url, commit.author.name, user.company, a POST endpoint and a duplicate path each fail a test. SURVIVE: merged_by.name, requested_reviewers[].name, head.user.location, a path row without backticks, and pr.json naming the issue-comments endpoint.
Mutations, hash tests (13): changing the account-name or shortcut hash, uppercase hex, a duplicate entry, a public type, a dropped entry, an http, non-Microsoft or site-root source, and a set missing one entry each fail. SURVIVE: changing or swapping the two 88-character key hashes (by design; the Fact Checker's recomputation is the control), and an OrdinalIgnoreCase set (equivalent mutant).

REQUIRED
W14-R1 (doc): rule 5 has no implementable home. It needs the §3.6 EMAIL detector (WI-R2) and §2 HMAC ids (key provider, WI-07s), but the allowlist assigns it to "WI-06/07". Neither depends on WI-R2 or the key provider, and WI-07s, which has both, is scan-only in its deliverable text. Fix: name the WI that applies rule 5, preferably WI-07s, which writes before disk and reuses its scan records so finding ids equal placeholder ids. Route a matching M0-plan WI-07s deliverable line (or a Depends-on change) to Gandalf.
W14-R2 (test-only): User_objects_keep_only_login_and_type checks only top-level user/author/committer. Rule 4 and the recorded decision ("any user object other than login and type") are undefended for other user-object properties and nested ones: merged_by.name, requested_reviewers[].name and head.user.location all pass. Also, a path row without backticks is invisible to the parser, so the default-deny check fails open. Fix: match user-object property names (user, author, committer, merged_by, assignee, assignees, requested_reviewers, owner, dismissed_by, sender) at any depth and require exactly one following segment in {login, type}. Assert that every table row in a file section is the header, the separator or a backticked path row.

Checks requested by Faramir:
1. Allowlist exclusions vs experiments: no exclusion breaks a planned measurement. head.ref, merged_by, requested_reviewers and author_association are used by no part of Exp 1-6, WI-06, WI-07 or WI-09 (user.type covers bot detection, and head.sha covers checkouts). The needed fields are kept: post-review rule dates, submitted_at/created_at, review-comment anchors (Exp 2 weak signal), changed_files, commits (F-2), parents (Exp 3 replay order).
2. Rule 5 vs E1: nothing anchors into PR body or commit-message text. pr:// and INV-ANC anchors resolve only to diff file paths and lines, and HunkRefs and the fingerprint use the diff. Replacement is single-line, so findings line numbers hold. Rule 5 is sound; only its owner is wrong (W14-R1).
3. F-1 and F-2 are correct and correctly non-blocking for WI-14. F-1: the REST pull object has no edit time, and GraphQL is POST, which T-CR-3 rejects. F-2: GitHub documents the 250-commit cap. Both live only in the allowlist doc and the inbox (advisory A1).

ADVISORIES
A1: Gandalf to reference F-1 in M0-plan WI-06 (manifest nullability, plus "unknown treated as edited") and F-2 in WI-07 acceptance (a test where commits > fetched fails closed).
A2: Pre-existing: WI-06 (d) "no email anywhere under author-visible/" conflicts with E1's raw diff.patch and files/**. Rule 5 cites (d) as if it covered only JSON. Gandalf to scope (d).
A3: The file-to-endpoint pairing is not tested. Suggest an expected-endpoint map per file.
A4: Integration: wiring DefaultSha256 = KnownPublicValueHashes.Sha256 fails WI-R1's EngineTests.Built_in_known_public_set_is_empty_until_wi14_delivers_it. Replace it with a positive KNOWN_PUBLIC test. WI-R1/R2 should confirm that some detector span can equal devstoreaccount1 or UseDevelopmentStorage=true exactly; otherwise those entries never match.
A5: Merge risk: main's working tree has 14 uncommitted lines appended at the same end-of-file point in agents/faramir/history.md. Expect an add/add conflict; keep both blocks in date order.
A6: Approving the hash half depends on the Fact Checker's independent recomputation of the two key hashes; the tests cannot defend them.

### 2026-12-10T20-10-59: WI-14 known-public emulator hashes: all 4 verified against Microsoft Learn (commit 8616ee5)
**By:** fact-checker
**What:** WI-14 known-public emulator hashes: all 4 verified against Microsoft Learn (commit 8616ee5)
**References:** faramir, WI-14, src/PrTooling.Redaction/KnownPublicValueHashes.cs
**Why:** Verified independently on 2026-12-10. I fetched both cited learn.microsoft.com pages (HTTP 200, no redirect), pulled the values out of the raw HTML with a regex, and hashed them with shasum -a 256 and openssl dgst -sha256. Both tools gave the same results.
1. Azurite/Storage Emulator account key: VERIFIED. The storage-configure-connection-string page (ms.date 2024-05-10) contains exactly one distinct 88-char base64 value, appearing twice, under "Configure a connection string for Azurite", described as a "well-known authentication key". Its hash is 0011cc25...9059.
2. Cosmos DB emulator key: VERIFIED. The cosmos-db/emulator page (ms.date 2026-09-01) contains exactly one distinct 88-char value, appearing twice, in the "Authentication" table, described as a "well-known authentication key". Its hash is aa654743...f615.
3. UseDevelopmentStorage=true: VERIFIED. It appears on the storage page as the shortcut and hashes to 4089d3e9...2fe1.
4. devstoreaccount1: VERIFIED. It appears on the storage page as the fixed account name and hashes to 4b2dd836...9e2e.
The citation URLs in KnownPublicValueHashes.cs match the pages. Commit 8616ee5 contains no raw emulator key. The only 88-char base64 strings are NuGet lockfile contentHash/resolved values, and none of them hash to either key.
Caveat (not blocking): the Cosmos page says the Windows emulator key can be customised. Only the default value is known-public, so a match on the exact hash is still correct.

### 2026-12-10T20-18-11: WI-05 re-review (edfc852): SIGN-OFF. B1 cleared. Ubuntu x64 CI condition becomes merge condition M1 (needs a push).
**By:** faramir
**What:** WI-05 re-review (edfc852): SIGN-OFF. B1 cleared. Ubuntu x64 CI condition becomes merge condition M1 (needs a push).
**References:** WI-05, WI-15, legolas, gimli, elrond, faramir-wi-15-sign-off-for-wi-05
**Why:** Scope: commit edfc852 on m0/wi-05-gh-config (on top of 635fab8), by successor Legolas. Review only.

B1 (path denylist bypass through APFS Unicode folding): CLEARED.
- End to end with the built Release CLI, a fake gh on PATH and a planted, valid, mode-600 config under fixtures/. Every route exited 2 and started 0 gh processes: fixtures, FIXTURES, U+FB01 "fixtures", "fixture" + U+017F, both folds together, a relative --config, a dot-dot path, and directory symlinks whose targets used the U+FB01 or U+017F spelling. The control (safe/) exited 0 with 2 gh calls. Three repeated runs gave byte-identical output. The refusal messages print the on-disk spelling "fixtures", which shows the refusal comes from RealPath and not from the pre-open spelling check. A folded "safe" spelling is accepted and prints the real spelling "safe".
- Variadic fcntl: six nint padding arguments are correct for Apple arm64. fd and cmd are named arguments and go in w0 and w1. Padding fills x2-x7. The 9th argument (an 8-byte pointer, aligned to 8) goes to [sp+0], which is where va_arg reads the first anonymous argument. Checked empirically: the shipped pad6 returned the real path. A wrong pad5 returned ret=0 with an empty buffer, so the kernel wrote somewhere else. The shipped code refuses that because a zero length gives null. A plain 3-argument call corrupted memory and crashed with AccessViolation. A wrong ABI therefore fails closed or crashes. It cannot produce a wrong but plausible path, because the buffer is freshly zeroed and the kernel only ever writes the fd's own path. x64, including Rosetta, uses the plain declaration. On SysV, variadic and named arguments share registers, and a garbage al is harmless. This has not been run on hardware.
- Linux /proc (probed in a dotnet/sdk:10.0 container). A file deleted from fixtures/ reads back as "/…/fixtures/a.json (deleted)". The parent is still fixtures, so it is refused. A file deleted from safe/ is accepted, which is correct: its content was opened from a safe directory. If /proc is unavailable or the path is not fully qualified, the read gives null and the file is refused. See A1 for the rename race.
- Windows: the \\?\ and \\?\UNC\ stripping is correct. It is also not load-bearing for the refusal: an unstripped path still splits into segments that include "fixtures". VOLUME_NAME_DOS fails, rather than returning a volume GUID path, when there is no drive letter, and that fails closed. FILE_NAME_NORMALIZED expands 8.3 names. None of this has been executed anywhere (see A3).

Gates: restore --locked-mode OK. build -warnaserror: 0 warnings, 0 errors. Full test in the worktree: 513 total, 497 passed, 16 skipped, 0 failed. The worktree was clean before and after. gitleaks 8.30.1 is pinned and checksum-verified (installed to a scratch dir). History scan: 18 commits, no leaks. In a `git archive` copy, PrtoolExecutableTests fails because there is no .git, so no source revision is stamped. That is not a code defect (A5).

MERGE CONDITION M1 (can only be met after a push): ubuntu-latest x64 CI must be green on the PR head. On Linux these RealPathTests run: The_real_path_check_refuses_an_open_file_under_fixtures_on_its_own, The_real_path_of_a_safe_open_file_is_its_full_path, A_handle_with_no_readable_path_is_refused, and A_link_named_fixtures_or_prtool_to_a_safe_directory_is_refused. They must show as passed, not skipped, in the CI log. Linux x64 is the first x64 execution of the /proc path.

Advisories (not blocking):
- A1: TOCTOU between open and reading the handle path. A file renamed from fixtures/ to safe/, or a fixtures/ parent directory renamed, after the open reads back as the new path and passes. This needs a concurrent local writer, which is already the accepted residual (WI-00 F1). Hardening: compare fstat(handle) dev/ino with stat(realPath), and refuse a trailing " (deleted)". This applies to macOS F_GETPATH as well.
- A2: Remove the ABI dependency. Use the non-variadic fgetattrlist(ATTR_CMN_FULLPATH) on macOS in place of variadic fcntl, or keep the padding and add a test asserting RealPath equals the expected path on macOS (the existing config-line test partly covers this).
- A3: No CI leg runs macOS x64 or Windows, so the GetFinalPathNameByHandleW code and the 8.3 test have never run. Either add windows-latest (and optionally macos-13) to CI, or record Windows and Intel macOS as unverified for M0.
- A4: Hard links. The handle path gives one of a file's names, so a hard link outside fixtures/ to a file inside it would pass. git does not create hard links, so this needs a local writer. Low.
- A5: PrtoolExecutableTests needs VCS metadata. Source-tarball builds will fail it. Consider skipping when no revision is available.

### 2026-12-10T19-52-45: WI-14 delivered: snapshot field allowlist v1 (a) and known-public emulator SHA-256 hashes (b); E1 amended for email replacement in author-visible text and commit messages
**By:** faramir
**What:** WI-14 delivered: snapshot field allowlist v1 (a) and known-public emulator SHA-256 hashes (b); E1 amended for email replacement in author-visible text and commit messages
**References:** docs/M0-plan.md WI-14, docs/security/snapshot-field-allowlist.md, docs/security/redaction-spec.md §3.7 E1, gimli, elrond, gandalf
**Why:** (a) docs/security/snapshot-field-allowlist.md is the only list of GitHub fields that fetch may write to the 7 WI-06 snapshot JSON files. It is default deny: output objects are built from listed paths and the response is never stripped. Sources are gh api GET endpoints only. There are no wildcards ([] means array element only). User objects keep login and type only. No email, name-of-person, verification, url or links fields. Rule 5: EMAIL-detector matches are replaced with [[REDACTED:EMAIL:id]] in author-visible strings (pr.json title and body, commits.json commit.message) and in post-review-commits.json commit.message, because trailers are commit-author identities. Eval-only review and comment bodies stay scan-only. redaction-spec E1 is amended to reference this. The reason: commit.verification.payload holds the raw commit with emails, and trailers put emails into message text. Neither is covered by "drop author/committer email" alone. Open items F-1 and F-2 are for Gimli and Gandalf. F-1: with GET only there is no body-edit time, so bodyEditedAfterReview is unknown; treat unknown as edited, or propose one fixed read-only GraphQL query as a T-CR-3 change. F-2: the pull commits endpoint caps at 250 commits, so fail closed when pr-raw commits exceeds the number fetched.
(b) src/PrTooling.Redaction/KnownPublicValueHashes.cs holds internal static KnownPublicValueHashes.Entries (label, lowercase hex SHA-256, Microsoft Learn URI) and .Sha256 (FrozenSet, ordinal). WI-R1 integrates with one line in Allowlists.cs: KnownPublicValues.DefaultSha256 { get; } = KnownPublicValueHashes.Sha256. Adding, changing or removing an entry needs Faramir's sign-off, because an entry suppresses redaction. Only vendor-published fixed development credentials qualify. The hashes were computed from the curl-downloaded Microsoft pages and cross-checked against an independent recollection of the values. An independent reviewer should recompute the two key hashes.

### 2026-12-10T20-22-16: WI-15 re-review of WI-R1 (e12ffdd): SIGN-OFF. B1-B4 cleared; three known leaks confirmed out of WI-R1 scope; spec §2/§3.1/§3.7/§3.8 amended (uncommitted in worktree); policy version stays 1.0.0; advisories A8-A13 added
**By:** faramir
**What:** WI-15 re-review of WI-R1 (e12ffdd): SIGN-OFF. B1-B4 cleared; three known leaks confirmed out of WI-R1 scope; spec §2/§3.1/§3.7/§3.8 amended (uncommitted in worktree); policy version stays 1.0.0; advisories A8-A13 added
**References:** gimli, elrond, galadriel, samwise, gandalf, WI-R1, WI-R2, WI-07s, WI-14, docs/security/redaction-spec.md, m0/wi-r1-redaction e12ffdd
**Why:** Verdict: SIGN-OFF for commit e12ffdd on m0/wi-r1-redaction, which sits on f4003c8. B1, B2, B3 and B4 are all cleared.

Gates were run in a fresh scratch clone at e12ffdd. Locked-mode restore succeeded. The build with -warnaserror gave 0 warnings and 0 errors. The full test run had 419 tests: 404 passed, 15 skipped, 0 failed. Redaction.Tests had 259. Note that a `git archive` copy fails exactly one test, Cli PrtoolExecutableTests.Built_prtool_prints_version_and_source_revision, because the archive has no .git and so no +sha. That failure comes from how the copy was made, not from a defect. gitleaks 8.30.1 installed with its checksum verified, and `history` found no leaks.

Original probes, re-run against e12ffdd: P1 (an AWS key in the category field), P2/P2b (a URL password next to a placeholder), P3, P4/P4b (C# concatenation in a file and in a diff), P5/P5b/P5c (a partial .pem with no BEGIN, through ExcludeFiles and Redact), P6 (a `\` line), P6b (an `index` line with a token), P6d and P9 (wrapped JSON) are all redacted now. Three still leak, and they are correctly outside WI-R1:
- P6c, a token in a `+++` path. Spec §2 says path-bearing headers are not scanned, and my original B4 HOW kept them unscanned on purpose (A2).
- P7, the `// integrity` comment. This is my A1, a detector/allowlist change that belongs in WI-R2 with a policy bump.
- P1b, digits in the category field. The text is no longer accepted as a placeholder, so B3a works. It still leaks only because there is no PAN detector before WI-R2 (§3.6).

New adversarial probes against the fixes:
- ClearedPaths. With no clear, a partial .pem is excluded. A clear in the wrong case is not honoured with an ordinal set. An `a/`-prefixed clear is not honoured. A rename .pem to .txt with only the new path cleared stays excluded. A rename .txt to .crt with only the old path cleared stays excluded. A cleared path is still excluded when a BEGIN appears in a removed line or in the `@@` function context. A quoted non-ASCII path, a path with a space and tab, a diff without a `diff --git` line, and CRLF diffs are all excluded. A marker look-alike in the middle of a .pem hunk keeps the rest of the hunk excluded. Mixed-case `.PeM` is excluded. By design, a caller can clear a path without having its content.
- Crafted placeholders. A placeholder with a valid category and a bogus id next to a token, nested placeholders, a URL password split around a placeholder, a Bearer token after a placeholder, AccountKey= after a placeholder, a lowercase category, KNOWN_PUBLIC next to a token, and a key in the id slot are all redacted. All three crafted inputs were idempotent.
- BEGIN variants. Escaped CRLF, double-escaped `\\n`, a closed key followed by an open key on the same line, BEGIN in a context line with the body in added lines, a YAML block, and CRLF diffs are all redacted. The 200-line cap holds as specified.
- Marker and header shapes. A marker with a trailing token, a marker followed by CR, a CR marker in the middle of a hunk, and `index`, mode, similarity or `GIT binary patch` lines with a token after them are all scanned and redacted.
- One leak looked like a header problem but is not. `old mode 100644ghp_...` leaked because the token detector does not fire when a digit comes right before the token (`x = 100644ghp_...` in a plain file also leaks). The line is classified Plain and scanned. See A13.

None of the remaining leaks is the same class as B1-B4:
- Q2d, a placeholder inserted inside a token, and Q2f, a certificate blob split by a placeholder into two halves below the size threshold. The placeholder stops the detector matching at all; no detected span is dropped. Producing this needs deliberate obfuscation. The LLM only ever sees redacted text, so it cannot produce it either.
- Q3a, a BEGIN marker split across string literals, and Q3i, lowercase markers.
- Q3k, a key body in a non-.pem hunk where no BEGIN is visible, and Q3f, where the BEGIN appears only in the `@@` function context. Q3f is a realistic case for module-level JS/Python/Go constants when only some body lines change. Q3f redacts the BEGIN in the header context, but the body lines leak.
- Q3j, a malformed marker look-alike in the middle of a key. Git cannot produce this in a well-formed diff.
- Q1k, path variants: `.pem.bak`, `.pem~`, trailing dot or space, ZWSP, Cyrillic e.
- Q4f, Q4g, Q4h: `diff --git <garbage>` and a `---`/`+++` pair in text that is not a diff, in the A2 path-header class.
- Q4i, a hex payload in a well-formed `index` line.

Spec (my action as owner): docs/security/redaction-spec.md is amended in the worktree /Users/andrew.poole/dev/evolved-pr-tooling/.claude/worktrees/agent-a6878ef9070fcd02d and is NOT committed. It should go on m0/wi-r1-redaction before merge. Changes:
- §2: closed category set; residual-segment idempotence rule with the inline-PEM exception; exact marker; structural header shapes.
- §3.1: the B1 closed/unclosed BEGIN rule, the escaped-`\n` split, the id over BEGIN through the last line, the END-line re-open rule, and the residuals now listed as out of scope.
- §3.7: the placeholder alternative now takes only the closed categories.
- §3.8: .pem/.crt excluded in diffs by default, the ClearedPaths contract, an ordinal comparer, and ASCII case-insensitive extension matching.
- Status line.

Policy version stays 1.0.0. WI-R1 has not merged or produced any stored, cached or egressed output, which matches the earlier pre-implementation precedent. Any change after merge bumps the version: WI-R2, including A1, goes to 1.1.0.

WI-14 (b): when the hashes from m0/wi-14-security 8616ee5 are plugged into KnownPublicValues at merge, Built_in_known_public_set_is_empty must be flipped in the same commit to assert exactly the four verified hashes. Do not delete it.

Advisories (A1-A7 still stand):
- A8 (WI-R2): add a rule that a BEGIN in the `@@` function context opens a block over that hunk side (Q3f). Add a body-run heuristic: two or more consecutive quoted or bare 64/76-character base64 lines become PRIVATE_KEY or CERTIFICATE_BLOB (Q3k, Q1k). Add regression tests.
- A9 (WI-07s): ClearedPaths is a public init property that any caller can fill. Prefer an opaque token, for example `FileExclusion.TryClear(path, isBinary, content) -> ClearedPath`, so a clear cannot exist without content. At minimum, copy the set into an ordinal set inside the redactor and add a WI-07s test that clears come only from Classify with content.
- A10: consider making `diff --git` lines that do not parse into two paths, and `---`/`+++` pairs outside a diff entry, Plain (Q4f-h). This is cheap and narrows A2.
- A11: IsPemLike could also match backup suffixes (`.pem.bak`, `.pem~`, `.orig`) and strip trailing dots and spaces (Q1k).
- A12: the spec no longer says `\ No newline` may carry a trailing `\r`. The CRLF form is scanned, which fails closed. That is acceptable and stated.
- A13 (WI-R2): check the token-detector left boundary. `<digits>ghp_...` is not detected. Gitleaks does not need a word boundary there.

### 2026-12-10T20-19-17: Plan and schema follow-ups on m0/plan-schema-followups (fba4ff3 on ef6e299): ruling 89a80e4e applied to the schema and README; WI-14 and review advisories routed to one work item each
**By:** gandalf
**What:** Plan and schema follow-ups on m0/plan-schema-followups (fba4ff3 on ef6e299): ruling 89a80e4e applied to the schema and README; WI-14 and review advisories routed to one work item each
**References:** elrond, faramir, gimli, samwise, galadriel, legolas, 89a80e4e, docs/schema/README.md §1 §2 §9.2, docs/schema/prstory.v1.schema.json $defs/path, docs/M0-plan.md WI-04 WI-06 WI-07 WI-07s WI-R2 WI-10, Elrond WI-16 review of WI-14 W14-R1 A1 A2 A4
**Why:** Branch m0/plan-schema-followups, commit fba4ff3, cut from ef6e299 (approved m0/schema-clarifications tip). Docs and schema only. Approved branches land unchanged.

Provenance: Gandalf, as schema owner and plan author, 2026-12-10, on the coordinator's brief. None of this is the user's own words.

Schema (ruling 89a80e4e, v1.0 fixed in place, no version bump):
- prstory.v1.schema.json $defs/path: pattern gains (?!.*/$). The description now reads "no empty segments (including a trailing '/')". $defs/path is defined only in the PrStory schema. ReviewState refers to it by $id, so it is covered too.
- README §2 Path bullet: states the path rule, including the trailing '/', and that a violation is INV-SCHEMA.
- README §9.2 stage 1: silent when the root has more than one schemaVersion, whatever the values. Stage 2: a duplicate member name in any object is INV-SCHEMA, detected in the validator's own JSON load before the schema check. README §1 cross-references this. Never INV-VER-1.
- Independent jsonschema check: both examples validate with 0 errors. Pattern vectors: a, a/b.txt and .github/x are accepted; a/, a/b/, /, /a, a//b, ./a and a/.. are rejected.

M0-plan routing (one work item each):
- WI-04: follow-ups (i) RepoPath.IsValid("a/") becomes false, and the RepoPathTests case flips; (ii) the WI-03 reader's pre-scan is silent on two or more schemaVersion members; (iii) collapse Core.Diff.DiffSide onto Core.Model.Side and the parser's path check onto RepoPath.IsValid. Redaction keeps its own DiffSide (ADR §4) and is mapped explicitly at the WI-07s boundary. New acceptance (e).
- WI-06: bodyEditedAfterReview is nullable, and null (unknown) is treated as edited (F-1, Faramir's option 1). The GraphQL option is out of scope (T-CR-3). Acceptance (d) is narrowed to pr.json, commits.json and the manifest, because diff.patch and files/** stay raw and scan-only per redaction-spec E1 (Elrond A2).
- WI-07: commit completeness deliverable and acceptance test. When the commits count exceeds the commits fetched (the endpoint caps at 250), fetch fails closed and writes no snapshot (F-2).
- WI-07s: applies allowlist rule 5. EMAIL matches are replaced with [[REDACTED:EMAIL:<id>]] before writing, in the pr.json title and body, the commits.json message and the post-review-commits.json message. Ids are reused from its scan records. Acceptance (e). Depends-on already listed WI-R2 (W14-R1 doc half).
- WI-R2: every new category goes into RedactionCategories.All. It must confirm that some detector span equals devstoreaccount1 and UseDevelopmentStorage=true exactly. Acceptance: case 28 covers all four known-public values (kept, INFO KNOWN_PUBLIC).
- WI-10: a trailing-'/' path gives INV-SCHEMA. "2.0" then "1.0" gives INV-SCHEMA only. A duplicated non-version key gives INV-SCHEMA.

Not changed here (other owners): the redaction-spec E1 row on this base does not yet mention rule 5, and Faramir's E1 amendment is on m0/wi-14-security. Threat-model T-EV-2 defers to WI-06 for bodyEditedAfterReview, so it needs no edit.

### 2026-12-10T20-12-32: WI-R1 rework (e12ffdd, successor to Galadriel): how B1-B4 were resolved; new ClearedPaths API; R1(b) round-bound test seam; masking and inline-PEM rules are pinned by deterministic tests because property 31 cannot see them
**By:** gimli
**What:** WI-R1 rework (e12ffdd, successor to Galadriel): how B1-B4 were resolved; new ClearedPaths API; R1(b) round-bound test seam; masking and inline-PEM rules are pinned by deterministic tests because property 31 cannot see them
**References:** faramir, elrond, galadriel, gimli, samwise, gandalf, WI-R1, WI-07s, WI-R2, WI-14, docs/security/redaction-spec.md, m0/wi-r1-redaction e12ffdd
**Why:** Commit e12ffdd on m0/wi-r1-redaction (on top of f4003c8). Faramir to re-sign (WI-15), Elrond to re-review (WI-16).

1. B1 (spec 3.1, Faramir to amend): a line whose last BEGIN marker has no END after it on the same line opens a block. If an escaped "\n" follows that BEGIN, the BEGIN line keeps its inline span (from the marker to the end of the line) and the block covers the following lines, through END, the view boundary or the 200-line cap. Otherwise the BEGIN line is itself a block line, as before. The block id is computed over the BEGIN line through the last line. A line that ends one block can open the next one: a second escaped key that starts after an END marker is also a block.
2. B2 / WI-07s API: there is a new `RedactionContext.ClearedPaths` and a new `IRedactor.ExcludeFiles(diff, excludedPaths, clearedPaths)` parameter. A .pem/.crt entry is excluded (reason private-key-pem) unless EVERY pem-like path of the entry (old and new, for renames) is in ClearedPaths. A BEGIN marker in the hunks excludes it even when cleared. WI-07s must fill ClearedPaths only from `FileExclusion.Classify(path, isBinary, content) == null` with the content supplied. Binary still takes precedence (reason binary) and the extension wins over both.
3. B3: `RedactionCategories.All` is the closed set. A reflection test fails if a constant is missing from it, so WI-R2 must add each new category there. B3b uses residual segments: a span is cut at existing placeholders, and only the parts outside them are redacted, each with its own placeholder. This keeps existing placeholder ids and stays idempotent. The inline-PEM span is still kept whole (Galadriel item 4; it may swallow a placeholder that was in the input).
4. B4: Marker means exactly `\ No newline at end of file`. Header lines need these shapes: `index <hex>..<hex>[ <mode>]`, `(new file|deleted file|old|new) mode <6 octal>`, `(dis)similarity index N%`, an exact `GIT binary patch`, and `literal|delta N` inside a binary patch. Anything else is Plain, so it is scanned, or replaced when it is in an excluded file. A non-marker `\` line inside a hunk ends the hunk, and the rest of that hunk is scanned in full (fail closed).
5. R1(b): the round bound is reachable through an internal test-seam constructor `Redactor(key, knownPublic, maxRounds)`, with `DefaultMaxRounds = 8`. A test with maxRounds 1 on an input that needs 2 rounds asserts UNSCANNABLE.
6. R1(c) CsCheck seeds: at 60k iterations, property 31 catches only the no-fixpoint mutation. Its seed 5w3KQpEBNPV2 is committed (InvariantTests.Case31_committed_failing_seeds_are_idempotent). Removing masking, or cutting the inline-PEM span, does not break idempotence: the fixpoint within one pass hides them, as Elrond noted. No failing seed exists for them, so deterministic tests pin them instead (PlaceholderTests R1_*, PrivateKeyTests Inline_key_overlapping...).
7. Not changed, as instructed: the A1 integrity-word rule (WI-R2 policy bump) and an empty KnownPublicValues (waits on WI-14 (b)). Faramir's re-run probes still show P6c (token in a `+++` path: path headers are unscanned per spec/A2), P7 (A1) and P1b (no PAN detector until WI-R2; the digits are no longer hidden as a placeholder). The policy version stays 1.0.0, because WI-R1 has not shipped. Faramir to confirm.

### 2026-12-09: Build two viewers, React and Blazor, and pick one by comparison

#### 2026-12-09T14-39-25: Build two viewers, React and Blazor, and pick one by comparison
**By:** Squad (user directive)
**What:** Build two viewers, React and Blazor, and pick one by comparison
**References:** docs/PLAN.md §11.1, gandalf, legolas
**Why:** User directive (2026-12-09), resolving PLAN.md §11.1: when the viewer work starts (M1), build TWO viewer UIs over the same ASP.NET Core API, one in React and one in Blazor, and choose between them by hands-on comparison. Consequences: (1) the Web API must be UI-agnostic, so all viewer logic that matters (grouping, classification, ranges, anchors, tours) lives in the API/Core, not the front end; (2) the solution layout should leave room for two front-end projects (e.g. PrTooling.Web.Api, PrTooling.Web.React, PrTooling.Web.Blazor); (3) the comparison criteria and outcome are recorded as an ADR alongside the form-factor ADR. Owner of the API contract: Gandalf; UI build: Legolas.

### 2026-12-09: Redaction placeholder format: [[REDACTED:<CATEGORY>:<hmac8>]], line-preserving, fail-closed, enforced by a RedactedText type

#### 2026-12-09T14-47-55: Redaction placeholder format: [[REDACTED:<CATEGORY>:<hmac8>]], line-preserving, fail-closed, enforced by a RedactedText type
**By:** Faramir
**What:** Redaction placeholder format: [[REDACTED:<CATEGORY>:<hmac8>]], line-preserving, fail-closed, enforced by a RedactedText type
**References:** docs/security/redaction-spec.md, gimli, galadriel, samwise, gandalf
**Why:** Placeholder is `[[REDACTED:<CATEGORY>:<id>]]` where id = first 8 hex of HMAC-SHA256(installation key, value). The key is 32 random bytes in `.prtool/redaction.key` (0600, never committed or logged). Redaction never adds or removes line breaks, so diff anchors and HunkRefs stay valid; columns may shift. Value-group detectors keep the key name (`Password=[[REDACTED:DB_PASSWORD:…]]`). PEM blocks become one placeholder per line. Lines over 8,192 chars or a regex timeout become UNSCANNABLE. Redaction is pure, deterministic and fails closed. The LLM client, cache, debug-capture and trace writers accept only `RedactedText`, which only the redactor can construct. RedactionPolicyVersion "1.0.0" goes into the LLM cache key, the egress audit, the snapshot manifest and PrStory.Producer. Why: stable ids let the model see reuse without seeing values; the HMAC stops dictionary reversal of low-entropy secrets; ASCII without <>{}"\ is safe in JSON, C#, HTML and markdown. Full spec: docs/security/redaction-spec.md.
**Amended (2026-12-09):** RedactedText construction rules (sealed class, internal ctor, not deserialisable) added; see "Redactor in its own assembly PrTooling.Redaction: AGREE" below.
**Amended (2026-12-09):** `llm ping` always uses a temporary in-memory key (the one exception to the file key), and the file-backed key provider is owned by WI-07s; see "User override: M0 design set approved ..." (R3-2) and Elrond's re-review (RR4) below.

### 2026-12-09: Fixture handling policy: raw snapshots local-only and scan-not-redact at fetch; fixtures/ default-deny in git; synthetic fixtures for tests and CI

#### 2026-12-09T14-48-01: Fixture handling policy: raw snapshots local-only and scan-not-redact at fetch; fixtures/ default-deny in git; synthetic fixtures for tests and CI
**By:** Faramir
**What:** Fixture handling policy: raw snapshots local-only and scan-not-redact at fetch; fixtures/ default-deny in git; synthetic fixtures for tests and CI
**References:** docs/security/threat-model.md, docs/PLAN.md §4.1 §4.4, gandalf, gimli, elrond
**Why:** 1) Raw PR snapshots go to `fixtures/raw/` only. They are never committed and never synced, and they are created owner-only (0700/0600). 2) At fetch, content is scanned rather than redacted, so anchors stay faithful. Applied before disk: key-material and binary files are excluded (pfx, p12, snk, jks, keystore, key, der, kdbx, ppk, and pem/crt files containing a private key), and commit author/committer emails are dropped (logins kept; reviewers pseudonymised in anything shared). 3) Findings go to `security-findings.json` with no values, `SECURITY:` lines go to stderr, and exit code 10 signals CRITICAL/HIGH findings. Removed lines count. 4) `.gitignore` default-denies `fixtures/*` except `fixtures/synthetic/` and `fixtures/README.md`. Gandalf may add negations for other committed fixture folders only via a recorded decision. 5) Committed tests and CI use synthetic fixtures only; fake secrets are built at runtime by a seeded factory, never as literals. 6) Linked work item text is not fetched in M0. 7) Retention: raw snapshots, .prtool cache, captures and traces are purged at the end of the experiment phase, or 90 days after the last write-up, whichever comes first (`prtool purge`). 8) Snapshot split on disk into author-visible/ and eval-only/, enforced in types and by an architecture test. Commits made after the first review count as eval-only. Legitimate business reason: deterministic benchmarking of review tooling on internal merged PRs. See docs/security/threat-model.md §1.
**Amended (2026-12-09), item 2:** how excluded text files appear in the stored diff is now line-preserving replacement (redaction-spec §3.8 "one line per hunk side" withdrawn), with the hunk-header function context also replaced; see "Excluded-file diff handling: AGREE with Gandalf's line-preserving replacement" below. Post-review eval-only rule in item 8 is defined in "Post-review commits are eval-only" below.
**Amended (2026-12-09), item 2:** "emails dropped before disk" now has one exception: the git fallback's two commit objects (merge base and head) under `.prtool/git`; see "Amend fixture-handling item 2: git fallback's two commit objects are the sole exception" below.
**Amended (2026-12-09), item 8:** "after the first review" is now "at or after T" (>=, UTC instants); see "Post-review rule amended to '>='" below.

### 2026-12-09: Egress and credential guardrails for M0: read-only gh wrapper, allowlisted HTTPS LLM host, no work-item text, deterministic scoring, egress audit

#### 2026-12-09T14-48-06: Egress and credential guardrails for M0: read-only gh wrapper, allowlisted HTTPS LLM host, no work-item text, deterministic scoring, egress audit
**By:** Faramir
**What:** Egress and credential guardrails for M0: read-only gh wrapper, allowlisted HTTPS LLM host, no work-item text, deterministic scoring, egress audit
**References:** docs/security/threat-model.md §4.1 §4.4 §4.8, galadriel, gimli, legolas
**Why:** gh wrapper: subcommand allowlist (auth status, pr view, pr diff, api GET only); POST/PATCH/DELETE, body fields and GraphQL mutations are rejected; repo allowlist (M0: the benchmark repository; specifics: docs/private/benchmark.md, local and untracked). Tokens are never on argv, never logged, never on disk; startup checks report presence only. LLM base URL must be HTTPS and host-allowlisted (plain HTTP allowed only for loopback); TLS validation is never disabled. The key comes from an env var first; reading another tool's config is opt-in, limited to a single field, and never copied anywhere. Egress scope in M0: diff, touched files, commit messages, PR title and body (Bugbot stripped). PR body and commit messages need user confirmation that they fall under the 'source code' approval (open item O-1). Work item text is excluded. Scoring stays deterministic (no LLM-as-judge over review comments) until approved. Egress audit goes to .prtool/audit/egress.jsonl as hashes and counts, never content. Viewer servers (M1, both React and Blazor) bind to 127.0.0.1 only, with AllowedHosts restricted, no wildcard CORS, and state changes requiring a custom header plus a per-launch token; markdown is sanitised and a CSP is set.
**Superseded in part (2026-12-09):** "PR body and commit messages need user confirmation ... (open item O-1)" is superseded: O-1 approved. "Scoring stays deterministic (no LLM-as-judge ...) until approved" is amended: LLM judge provisionally approved (O-4), deterministic scoring stays primary. See "LLM egress approvals: PR text in scope (O-1) ..." below.
**Amended (2026-12-09):** "The key comes from an env var first; reading another tool's config is opt-in, limited to a single field, and never copied anywhere" is superseded: prtool reads its LLM configuration only from its own process environment and never parses another tool's settings files. See "prtool reads only its own process environment ..." (Gimli) below. The allowlisted LLM host is the approved LLM gateway host; see "Fetch falls back to local git for truncated diffs ..." (directive C) below.

### 2026-12-09: Solution layout and stack (ADR-0001): net10.0 LTS, Core pure, separate Redaction and Store.Evaluation assemblies, Web.Api + React + Blazor reserved for M1, CPM + lock files, OTel from day one, CI build/test/format on every push

#### 2026-12-09T14-54-32: Solution layout and stack (ADR-0001): net10.0 LTS, Core pure, separate Redaction and Store.Evaluation assemblies, Web.Api + React + Blazor reserved for M1, CPM + lock files, OTel from day one, CI build/test/format on every push
**By:** Gandalf
**What:** Solution layout and stack (ADR-0001): net10.0 LTS, Core pure, separate Redaction and Store.Evaluation assemblies, Web.Api + React + Blazor reserved for M1, CPM + lock files, OTel from day one, CI build/test/format on every push
**References:** docs/adr/ADR-0001-solution-layout-and-stack.md, docs/M0-plan.md, gimli, galadriel, legolas, elrond, faramir
**Why:** See docs/adr/ADR-0001-solution-layout-and-stack.md (status Proposed until Elrond review + user answers Q1-Q7).
- Target net10.0 (LTS); global.json pins exact 10.0.x SDK with latestPatch. Q1: .NET 11 only if user wants it.
- Projects (M0): Core (pure; model, diff parser + HunkRef, validator, URIs, IntervalSet), Redaction (pure, BCL only), GitHub (read-only gh wrapper), Store (author-visible snapshot), Store.Evaluation (eval-only snapshot, separate assembly), Llm (M.E.AI over LiteLLM; accepts RedactedText only), Cli (prtool, composition root, OTel config). Deferred: Analysis, Authoring, Web.Api, Web.React, Web.Blazor (viewers talk to Web.Api over HTTP only, Blazor included, so the comparison is fair).
- Diff parser moved from Analysis to Core because the validator needs it and Core must stay pure.
- Dependency rules enforced by PrTooling.Architecture.Tests via reflection (Authoring must never reference Store.Evaluation).
- Packages: Microsoft.Extensions.AI(+OpenAI), Microsoft.Extensions.Http.Resilience (one retry layer only), System.CommandLine 2.x, System.Text.Json source-gen strict, OpenTelemetry, xunit.v3, CsCheck, Verify.XunitV3; no FluentAssertions (commercial licence); JSON Schema test validator Corvus.Json.Validator unless JsonSchema.Net licence is confirmed (Q7).
- CPM + transitive pinning, packages.lock.json + --locked-mode, NuGetAudit, nuget.config clear + source mapping.
- CI (GitHub Actions assumed, Q2): restore locked, build -warnaserror, test, dotnet format --verify-no-changes; SHA-pinned actions, contents: read, no secrets, no gh/LLM/fixtures/raw in CI.
- Paths: fixtures/synthetic/ (committed), fixtures/raw/<owner>/<repo>/<n>/{author-visible,eval-only}/ (gitignored), .prtool/{cache,debug,audit,traces,stories}/ (gitignored).
Trade-off: more projects and ceremony up front in exchange for compiler/CI-enforced invariants (no I/O in Core, no eval leak, no logic in viewers).
**Amended (2026-12-09):** "status Proposed until Elrond review" is closed: the user approved the M0 design set (ADR-0001 included) over Elrond's third REJECT; see "User override: M0 design set approved ..." below. Q2 answered (GitHub + Actions, directive F). Scoring is split into deterministic Scoring and a Scoring.Judge component (Elrond R2). M0 secret scan is gitleaks (ADR §8); see "M0 secret scan is gitleaks ..." below.

### 2026-12-09: PrStory/ReviewState schema versioning: schemaVersion MAJOR.MINOR, one schema file per MAJOR updated in place for additive MINORs, additionalProperties:false everywhere, readers reject unknown MAJOR or newer MINOR

#### 2026-12-09T14-54-38: PrStory/ReviewState schema versioning: schemaVersion MAJOR.MINOR, one schema file per MAJOR updated in place for additive MINORs, additionalProperties:false everywhere, readers reject unknown MAJOR or newer MINOR
**By:** Gandalf
**What:** PrStory/ReviewState schema versioning: schemaVersion MAJOR.MINOR, one schema file per MAJOR updated in place for additive MINORs, additionalProperties:false everywhere, readers reject unknown MAJOR or newer MINOR
**References:** docs/schema/README.md, docs/schema/prstory.v1.schema.json, docs/schema/reviewstate.v1.schema.json, samwise, gimli, galadriel
**Why:** docs/schema/prstory.v1.schema.json ($id urn:prtool:schema:prstory:1) and reviewstate.v1.schema.json (urn:prtool:schema:reviewstate:1), draft 2020-12.
- schemaVersion "1.N". MINOR = only additive optional fields, new tag enum values, loosened constraints. Anything else = MAJOR = new *.v2.schema.json + migration + ADR.
- additionalProperties:false everywhere and JsonUnmappedMemberHandling.Disallow in C#: catches LLM producer typos/inventions. Cost: an older reader rejects a newer minor; accepted because tool and schema ship together (INV-VER-1).
- Contract decisions bundled in v1.0: anchors are relative to the document prRef (pr:// URI is the textual form; default side head, ?side=base for base; 1-based inclusive lines; line-based only); Change covers a whole hunk or an explicit selection of it; explicit ungroupedChangeIds bucket (disjoint from groups); Producer.kind adds "tool" (deterministic, e.g. prtool story baseline) besides author/retroAuthor; Producer.redactionPolicyVersion required for retroAuthor (Faramir ask); absent Change.class = unclassified and MUST be treated as significant; links in markdown are pr://, comment://, group:// and must all be declared in Comment.links and resolve.
- Invariants the schema cannot express are numbered INV-* codes in docs/schema/README.md; the validator reports those codes and Samwise tests assert on them.

### 2026-12-09: HunkRef and diff binding are content-blind: positional HunkRef (paths + hunk header numbers) and a shape-only diffFingerprint (dfp1-), never a hash of line content

#### 2026-12-09T14-54-43: HunkRef and diff binding are content-blind: positional HunkRef (paths + hunk header numbers) and a shape-only diffFingerprint (dfp1-), never a hash of line content
**By:** Gandalf
**What:** HunkRef and diff binding are content-blind: positional HunkRef (paths + hunk header numbers) and a shape-only diffFingerprint (dfp1-), never a hash of line content
**References:** docs/schema/README.md, docs/security/redaction-spec.md, faramir, gimli, samwise
**Why:** Initially designed HunkRef as a SHA-256 over hunk content and diffSha256 over the raw diff. Rejected after Faramir's redaction-spec §1.4 (no unsalted hash of values): stories may be sent to an LLM or shared, and an unsalted content hash over an otherwise-known (redacted) hunk lets a low-entropy secret be brute-forced.
Decision: h1- ref = first 16 hex of SHA-256("prtool-hunkref-v1\n"+oldPath+"\n"+newPath+"\n"+"oS,oC,nS,nC\n"); f1- ref for hunk-less file entries over paths + status; PrStory.diffFingerprint = dfp1- SHA-256 over file entries, hunk positions and per-line prefix characters only. Content binding comes from prRef base/head SHAs. The raw diffSha256 stays local in the snapshot manifest only.
Trade-offs: refs are positional (change when a hunk shifts; cross-head mapping is Exp 3's diff-of-diffs job, not ref equality); refs are unique within a diff by construction (no duplicate suffix needed). Reference vectors are in docs/schema/README.md §4, computed by an independent script; the C# implementation must reproduce them.
**Endorsed (2026-12-09):** Faramir agrees, with a condition that callers also assert story.prRef == manifest.prRef; see "Content-blind HunkRef and diff binding: AGREE" below.

### 2026-12-09: Property-testing library: CsCheck (not FsCheck)

#### 2026-12-09T14-54-46: Property-testing library: CsCheck (not FsCheck)
**By:** Gandalf
**What:** Property-testing library: CsCheck (not FsCheck)
**References:** docs/adr/ADR-0001-solution-layout-and-stack.md, samwise
**Why:** CsCheck for all property tests (HunkRef/fingerprint, diff units, pr:// round-trip, IntervalSet laws, serialisation stability, baseline validity, mutation tests, redactor line-preservation/idempotence/fuzz).
Why: C#-first generator composition; integrated size-based shrinking through composed generators without hand-written shrinkers (we need custom generators for diffs, stories, interval sets); prints and pins seeds; model-based/parallel testing useful for Exp 3 re-mapping. FsCheck 3 is mature but F#-first and drags in FSharp.Core.
Trade-off: smaller community, fewer examples. Failing seeds must be committed as regression cases.

### 2026-12-09: Redactor lives in its own pure assembly PrTooling.Redaction, not PrTooling.Core (partial rejection of Faramir's proposal)

#### 2026-12-09T14-54-50: Redactor lives in its own pure assembly PrTooling.Redaction, not PrTooling.Core (partial rejection of Faramir's proposal)
**By:** Gandalf
**What:** Redactor lives in its own pure assembly PrTooling.Redaction, not PrTooling.Core (partial rejection of Faramir's proposal)
**References:** docs/security/redaction-spec.md, docs/M0-plan.md, faramir, galadriel, gimli, samwise
**Why:** Faramir proposed PrTooling.Core for the redactor. **[SUPERSEDED 2026-12-09: Faramir withdrew the PrTooling.Core proposal and agrees with PrTooling.Redaction; see "Redactor in its own assembly PrTooling.Redaction: AGREE" below.]** Decision: separate BCL-only, pure project PrTooling.Redaction holding RedactedText (internal ctor), RedactionRecord, SecretFinding, RedactionContext, severity, policy version and detectors. Key is passed as bytes; file-backed key provider (.prtool/redaction.key, 0600) lives in Cli.
Why: RedactedText must be constructible only by the redactor; in its own assembly the trust boundary is one small project (InternalsVisibleTo only its test project), whereas in Core every Core type could construct it. Still pure and deterministic as the spec requires. Cost: one more project.
Ownership: Galadriel implements (WI-R1 engine + types + PEM/provider tokens/allowlists/exclusions; WI-R2 remaining detectors); Samwise writes redaction-spec §8 tests (WI-R3); Gimli wires scan-only mode into fetch with exit code 10 (WI-07s); Faramir signs off.

### 2026-12-09: Post-review commits are eval-only: a commit is eval-only if its author date OR committer date is after the first review event (adopts Faramir T-EV-2, broadened)

#### 2026-12-09T14-54-53: Post-review commits are eval-only: a commit is eval-only if its author date OR committer date is after the first review event (adopts Faramir T-EV-2, broadened)
**By:** Gandalf
**What:** Post-review commits are eval-only: a commit is eval-only if its author date OR committer date is after the first review event (adopts Faramir T-EV-2, broadened)
**References:** docs/M0-plan.md WI-06, docs/security/threat-model.md T-EV-2 T-EV-3, gimli, faramir, galadriel
**Why:** T = earliest of all reviews' submittedAt (any state, any author incl. bots such as Bugbot) and all inline review comments' createdAt. Commit is eval-only (eval-only/post-review-commits.json) if authorDate > T OR committerDate > T; using either errs towards exclusion (rebased pre-review commits may be excluded, the safe direction). No reviews/inline comments: all commits author-visible. Fixup diffs remain in the final diff (unavoidable; every write-up must say so, T-EV-3). Manifest records firstReviewAt and bodyEditedAfterReview. Option to author against the pre-review diff (a benchmark PR) deferred to M1 as Q-M0-5.
**Endorsed (2026-12-09):** Faramir agrees; optional, non-blocking tightenings (">= T", non-bot issue comments) proposed in "Post-review commits eval-only ...: AGREE" below.
**Amended (2026-12-09):** "after the first review event" / "authorDate > T OR committerDate > T" is superseded by ">=": a commit is eval-only if its author or committer date is at or after T, compared as UTC instants; pending reviews with null submittedAt do not count, dismissed reviews do. T is unchanged. See "Post-review rule amended to '>='" (Bilbo) below.

### 2026-12-09: LLM egress approvals: PR text in scope (O-1), local test trace values in scope (O-3), LLM judge provisionally approved (O-4)

#### 2026-12-09T14-57-28: LLM egress approvals: PR text in scope (O-1), local test trace values in scope (O-3), LLM judge provisionally approved (O-4)
**By:** Squad (user directive)
**What:** LLM egress approvals: PR text in scope (O-1), local test trace values in scope (O-3), LLM judge provisionally approved (O-4)
**References:** docs/security/threat-model.md §5, faramir, galadriel
**Why:** User answers on 2026-12-09 to Faramir's open items in docs/security/threat-model.md section 5:
- O-1 APPROVED: the LiteLLM source-code approval also covers PR titles, PR bodies and commit messages. The single switch that turns off PR body and commit messages stays in the code, but it is on by default. Redaction still applies before anything leaves the machine.
- O-3 APPROVED: variable values captured from Exp 6 debugger runs may be sent to the LLM for narration. The user's condition: these are locally run tests against emulators, never production data. Every safeguard in the redaction spec still applies to captured variables: redaction, depth and size caps, a scrubbed environment and a check that rejects non-local endpoints.
- O-4 PROVISIONALLY APPROVED ("yes I think so", explanation requested): an LLM judge may score retro-authored stories against human review comments and post-review commits. Deterministic scoring remains the primary metric, and the judge is reported separately and labelled. The coordinator is explaining the trade-off to the user; revisit if the user withdraws.
- O-2 OPEN: the user does not know the coding agents' model routes. Observed: Claude Code in this session uses a custom ANTHROPIC_BASE_URL whose host is the approved LLM gateway host (the organisation's gateway). The GitHub Copilot CLI route has not been verified.
- The user approved the recommended deny-read rules for coding agents on fixtures/raw/, .prtool/ and .env*. The coordinator does not edit .claude/, so the user applies them.
Supersedes the O-1 confirmation requirement and amends the LLM-as-judge restriction in "Egress and credential guardrails for M0" above.
**Amended (2026-12-09):** "O-4 PROVISIONALLY APPROVED" is now CONFIRMED; "O-2 OPEN" is now RESOLVED (both Claude Code and GitHub Copilot providers approved, both via the organisation's LiteLLM gateway); the deny-read rules have been applied by the user to .claude/settings.json. See "O-2 resolved, O-4 confirmed, M0 gate uses 5 core PRs ..." below.

### 2026-12-09: Excluded-file diff handling: AGREE with Gandalf's line-preserving replacement (WI-06), plus one required amendment: the hunk-header function context must also be replaced

#### 2026-12-09T14-58-09: Excluded-file diff handling: AGREE with Gandalf's line-preserving replacement (WI-06), plus one required amendment: the hunk-header function context must also be replaced
**By:** Faramir
**What:** Excluded-file diff handling: AGREE with Gandalf's line-preserving replacement (WI-06), plus one required amendment: the hunk-header function context must also be replaced
**References:** docs/M0-plan.md WI-06, docs/security/redaction-spec.md §3.8 §8.29, docs/security/threat-model.md T-SD-4, gandalf, gimli, samwise, elrond
**Why:** AGREE. redaction-spec §3.8 "one line per hunk side" is withdrawn: it broke hunk counts, §1.2 line preservation and the dfp1- fingerprint. New §3.8 matches M0-plan WI-06: each hunk body line of an excluded text file keeps its prefix (' ', '+', '-') and its content becomes [[REDACTED:EXCLUDED_FILE:<id>]] (id = keyed HMAC over the path per §2); '\' marker lines unchanged; trailing \r kept; diff --git/index/---/+++ lines and @@ ranges unchanged, so HunkRefs and fingerprint equal the original's.

REQUIRED AMENDMENT (conflicts with WI-06 "Headers are unchanged"): the function context after the closing @@ must be replaced by the same placeholder (or dropped). Git fills it from the nearest preceding line starting with a letter, '_' or '$'; in a .key/.pem file that is a base64 line of the private key itself, so "headers unchanged" stores key material. It is excluded from h1-/dfp1- input, so the fix changes no ref or fingerprint. Fix wanted in docs/M0-plan.md WI-06: "Headers are unchanged" -> "diff --git/index/---/+++ lines and @@ ranges are unchanged; the function context after the closing @@ is replaced by the same placeholder." and drop "Faramir to confirm". Test: redaction-spec §8 case 29 updated.

Clarification requested (not a contradiction): WI-06 diffSha256 should be defined over the stored diff.patch bytes (after exclusion), so re-reads verify and no hash over excluded key content persists.

### 2026-12-09: Content-blind HunkRef and diff binding: AGREE (h1-/f1-/dfp1- hash only paths, header numbers and prefix chars)

#### 2026-12-09T14-58-13: Content-blind HunkRef and diff binding: AGREE (h1-/f1-/dfp1- hash only paths, header numbers and prefix chars)
**By:** Faramir
**What:** Content-blind HunkRef and diff binding: AGREE (h1-/f1-/dfp1- hash only paths, header numbers and prefix chars)
**References:** docs/schema/README.md §4, docs/security/redaction-spec.md §1.4, docs/security/threat-model.md T-SD-6, gandalf, samwise
**Why:** AGREE. This is the correct application of redaction-spec §1.4: stories are shareable and LLM-bound, and an unsalted hash over a hunk whose other lines are visible in redacted form lets a low-entropy secret be brute-forced. Spec §1.4 now states the corollary (content-blind ids in any derived/shareable artefact; content hashes only as local integrity/cache keys under fixtures/raw or .prtool, never copied into stories, findings, logs, spans or exports). Threat model adds T-SD-6 and a checklist item.

Condition (not a contradiction): content-blind means the fingerprint does not bind content; binding is via prRef base/head SHAs. Any caller validating a story against a snapshot (prtool validate / WI-10 harness) must also assert story.prRef == manifest.prRef. Request Gandalf/Samwise add this as an INV or a caller check.

### 2026-12-09: Redactor in its own assembly PrTooling.Redaction: AGREE (stronger than my Core proposal), with type-construction rules for RedactedText

#### 2026-12-09T14-58-17: Redactor in its own assembly PrTooling.Redaction: AGREE (stronger than my Core proposal), with type-construction rules for RedactedText
**By:** Faramir
**What:** Redactor in its own assembly PrTooling.Redaction: AGREE (stronger than my Core proposal), with type-construction rules for RedactedText
**References:** docs/adr/ADR-0001-solution-layout-and-stack.md, docs/M0-plan.md WI-R1 WI-R3, docs/security/redaction-spec.md §1.6 §4 §8.40, galadriel, samwise, elrond
**Why:** AGREE; I withdraw the PrTooling.Core proposal. A separate BCL-only assembly makes the RedactedText trust boundary one small project. Spec §1.6 and §4 updated; key provider interface in Redaction, file-backed provider in Cli.

Construction rules added to redaction-spec §4 and test 40 (WI-R1/WI-R3 must implement): RedactedText is a sealed class (not a record: a `with` expression would copy it with raw text; not a struct: `default` bypasses the ctor), internal ctor, no public/init setters, no implicit conversion from string; InternalsVisibleTo only PrTooling.Redaction.Tests; not deserialisable (no JsonConstructor/converter/source-gen contract) - cache/debug read-back goes through the redactor again (idempotent). Boundary guards against mistakes, not hostile in-process code (reflection).
**Amended (2026-12-09):** test 40 acceptance is split: ADR §4 reference checks under WI-01(d), RedactedText construction checks under WI-R1; see "User override: M0 design set approved ..." (R3-3) below.

### 2026-12-09: Post-review commits eval-only if author OR committer date > first review/inline comment (bots included): AGREE; two optional tightenings requested

#### 2026-12-09T14-58-22: Post-review commits eval-only if author OR committer date > first review/inline comment (bots included): AGREE; two optional tightenings requested
**By:** Faramir
**What:** Post-review commits eval-only if author OR committer date > first review/inline comment (bots included): AGREE; two optional tightenings requested
**References:** docs/M0-plan.md WI-06, docs/security/threat-model.md T-EV-2 T-EV-3, gandalf, gimli
**Why:** AGREE. Broadening my T-EV-2 (author date after first review submission) to either date, inline comments and bot reviews is the safe direction. threat-model T-EV-2 and the M0 checklist now state Gandalf's rule verbatim (T, OR rule, no-reviews case, firstReviewAt/bodyEditedAfterReview, fixups remain in final diff per T-EV-3).

Recorded residuals, with optional tightenings for Gandalf/Gimli (not blocking M0, no doc conflict):
1. Top-level PR conversation (issue) comments do not move T, yet humans sometimes give review feedback there. Suggest: include issue comments by non-bot accounts other than the PR author; exclude bot issue comments (CI/deploy chatter would otherwise make every commit eval-only). Measure the effect on the 10 candidate PRs during WI-07 before deciding.
2. Use ">= T" rather than "> T" (second-resolution timestamps; ties should err to eval-only). Compare as UTC instants; ignore pending reviews with null submittedAt; dismissed reviews still count.
3. Commit dates are client-set; acceptable for an internal repo, stated as residual.
**Amended (2026-12-09):** tightening 2 (">= T", UTC instants, pending/dismissed handling) is adopted; see "Post-review rule amended to '>='" (Bilbo) below. Tightening 1 (issue comments) remains open.

### 2026-12-09: O-2 resolved, O-4 confirmed, M0 gate uses 5 core PRs, WI-03 moved to Legolas, deny-read rules applied

#### 2026-12-09T15-02-40: O-2 resolved, O-4 confirmed, M0 gate uses 5 core PRs, WI-03 moved to Legolas, deny-read rules applied
**By:** Squad (user directive)
**What:** O-2 resolved, O-4 confirmed, M0 gate uses 5 core PRs, WI-03 moved to Legolas, deny-read rules applied
**References:** docs/M0-plan.md WI-03, legolas, gimli, gandalf
**Why:** User answers on 2026-12-09:
- O-2 RESOLVED: both the Claude Code and GitHub Copilot model providers are approved and trusted for this repo's source. Both route through the organisation's LiteLLM gateway (the approved LLM gateway host).
- O-4 CONFIRMED: an LLM judge may interpret human reviewer comments when scoring retro-authored stories. Deterministic scoring remains the primary metric, and judge scores are reported separately and labelled.
- Deny-read rules for fixtures/raw/**, .prtool/**, .env and .env.* have been added by the user to .claude/settings.json and are now enforced.
- M0 exit gate (PLAN 4.5): `prtool fetch` must work on the 5 benchmark-core PRs (the M0 exit-gate PRs), not all 10. The other 5 are optional for M0.
- Rebalance: WI-03 (core types, pr:// URIs, interval sets) moves from Gimli to Legolas. docs/M0-plan.md needs updating after Elrond's review.
- An initial commit on main is approved.

### 2026-12-09: M0 design set review: REJECT (10 required changes; schema, coverage invariants, examples and .gitignore are sound)

#### 2026-12-09T15-03-35: M0 design set review: REJECT (10 required changes; schema, coverage invariants, examples and .gitignore are sound)
**By:** Elrond
**What:** M0 design set review: REJECT (10 required changes; schema, coverage invariants, examples and .gitignore are sound)
**References:** gandalf, faramir, docs/M0-plan.md, docs/adr/ADR-0001-solution-layout-and-stack.md, docs/security/threat-model.md, docs/security/redaction-spec.md
**Why:** Verdict: REJECT. What passed: the examples validate against both schemas (draft 2020-12, jsonschema). All 4 HunkRef vectors and the dfp1- fingerprint reproduce from an independent script. The example story passes coverage (no uncovered or double-covered units) and grouping (GRP-7/8). Schema negative checks bite. No secret-shaped literals or real emails in the reviewed files. In .gitignore, fixtures/raw, .prtool and .env* are ignored while fixtures/synthetic, README, .env.example and the config/lock/CI files stay committable. INV-COV-1..7 + GRP-7/8 + DIFF-1..3 do guarantee exactly-one coverage and grouped-or-ungrouped.

Required changes:
R1 (Faramir, threat-model.md §5, T-EG-2, T-AG-1): O-1/O-3/O-4 are still shown as open or needing approval; the user approved them (inbox user directive). Record the approvals and their conditions: the O-1 switch stays and is on by default; O-3 safeguards; O-4 keeps deterministic scoring primary and reports the judge separately with a label. Also record O-2 partial info and that the deny rules are approved.
R2 (Gandalf, ADR-0001 §4 Scoring row, M0-plan §7): 'deterministic only until LLM-as-judge is approved' and 'Scoring must NOT reference Llm' contradict O-4. WI-01(d) would encode a rule that blocks the approved judge. Fix: split deterministic scoring (no Llm) from a judge component (may reference Llm + Store.Evaluation, never referenced by Authoring/Web.Api; RedactedText egress).
R3 (Gandalf, M0-plan WI-14(c),(d), Q-M0-3): stale. O-1 is approved and Faramir has confirmed the partition rule (inbox). Update them, and place the O-1 on-by-default switch in a work item (M1 Authoring forward note acceptable).
R4 (Gandalf + Faramir): the post-review comparison is inconsistent. WI-06 says 'at or after T'. decisions.md and threat-model T-EV-2 and the §6 checklist say 'after/later than'. Gandalf records the >= amendment via squad_decide; Faramir aligns T-EV-2 and the checklist.
R5 (Gandalf, M0-plan WI-R1/WI-R2 acceptance): the test split does not match the detector split. Tests 8, 9, 15, 16 and 17 exercise §3.2 detectors, which WI-R1 delivers, but they are assigned to WI-R2. Test 35 needs the §3.3/§3.4 detectors from WI-R2 but is assigned to WI-R1. Move 8/9/15/16/17 to R1 and 35 to R2.
R6 (Faramir, redaction-spec §8 test 39): the test says a fake gh token appears 'only in the Authorization header' of the LLM request. That contradicts T-CR-2 and WI-05, under which our process never holds the gh token. Fix: the gh token appears nowhere; the LiteLLM key appears only in the LLM Authorization header.
R7 (Faramir, threat-model T-PI-2): the link-scheme allowlist omits group://, which schema README §7.2 defines.
R8 (Faramir, threat-model §3 data flow): paths fixtures/raw/<repo>/<n>/ and 'fixtures/raw/.../stories' contradict ADR/WI-06 fixtures/raw/<owner>/<repo>/<n>/ and .prtool/stories/. Also T-SD-5 owner is Gimli, but WI-R1 assigns the engine and §3.9 limits to Galadriel; the redaction-spec header's implementers line is similarly stale.
R9 (Gandalf, M0-plan): threat-model M0 mitigations have no work item. T-SC-1 needs CODEOWNERS over dependency files; T-CR-5 needs a .env.example with no values. Add them to WI-01 and WI-08, or Faramir reclassifies them.
R10 (Gandalf, M0-plan WI-14, WI-R3): WI-14 has no acceptance criteria. WI-R3's acceptance 'GitHub push protection and Aikido raise nothing on the repo' cannot be tested while there is no remote (ADR Q2). Replace it with a local scan, or make it conditional on Q2.

Advisories are in the review report.
**Superseded (2026-12-09):** R1-R10 all cleared per Elrond's re-review below. The M0 design review is closed by the user override; see "User override: M0 design set approved ..." below.

### 2026-12-09: Fetch falls back to local git for truncated diffs; GitHub + Actions hosting; prtool reuses Claude Code's LiteLLM config

#### 2026-12-09T15-03-47: Fetch falls back to local git for truncated diffs; GitHub + Actions hosting; prtool reuses Claude Code's LiteLLM config
**By:** Squad (user directive)
**What:** Fetch falls back to local git for truncated diffs; GitHub + Actions hosting; prtool reuses Claude Code's LiteLLM config
**References:** docs/M0-plan.md WI-06/07/08/09, galadriel, gimli, faramir
**Why:** User answers on 2026-12-09:
- E: when `gh pr diff` truncates a diff (expected for two of the M0 exit-gate PRs), `prtool fetch` may fetch the base and head commits with local git and compute the diff itself, for example with a shallow or partial clone into a gitignored location under `.prtool/`. The snapshot manifest records which method was used. The gh wrapper stays read-only and allowlisted, and git access must be read-only too: fetch or clone only, never push.
- F: the repo will be hosted on GitHub, with CI on GitHub Actions. There is no remote yet.
- C: prtool's LLM client reuses the user's existing Claude Code configuration. The base URL comes from ANTHROPIC_BASE_URL (the organisation's LiteLLM gateway, the approved LLM gateway host), and auth comes from ANTHROPIC_CUSTOM_HEADERS.
  - Galadriel confirms at M0 whether the gateway also serves an OpenAI-compatible endpoint (PLAN 3) or whether the client should use the Anthropic Messages format through Microsoft.Extensions.AI.
  - Header values are credentials and must never be logged, cached, put in debug captures or written to .squad/.
  - The allowlisted LLM host is the approved LLM gateway host.
  - The default model follows ANTHROPIC_MODEL or ANTHROPIC_DEFAULT_*_MODEL unless overridden by prtool config.
**Amended (2026-12-09):** E's "shallow or partial clone" is narrowed to exactly two commit objects (`git fetch --depth=1 --filter=blob:none` of merge base and head into an empty bare repo); see "Amend fixture-handling item 2 ..." below, with read-side constraints in "User override ..." (R3-1). C's values reach prtool only via its own process environment; see "prtool reads only its own process environment ..." below.

### 2026-12-09: Retro: M0 design set REJECT. Stale and cross-doc-inconsistent text reached review. 3 process changes for the build phase

#### 2026-12-09T15-05-23: Retro: M0 design set REJECT. Stale and cross-doc-inconsistent text reached review. 3 process changes for the build phase
**By:** Gandalf
**What:** Retro: M0 design set REJECT. Stale and cross-doc-inconsistent text reached review. 3 process changes for the build phase
**References:** elrond, faramir, bilbo, squad, decisions/inbox/elrond-m0-design-set-review-reject-10-required-changes-schema-coverage-invariants-examp.md, docs/M0-plan.md, docs/adr/ADR-0001-solution-layout-and-stack.md, docs/security/threat-model.md, docs/security/redaction-spec.md
**Why:** Retrospective (after-trigger: reviewer rejection). Facilitator: Gandalf. Participants: Gandalf, Faramir (authors), Elrond (reviewer), Bilbo (reviser).

1. What happened (facts)
- Gandalf (ADR-0001, schemas, M0-plan) and Faramir (threat-model, redaction-spec) drafted in parallel. Faramir then reconciled against Gandalf's docs, and Gandalf amended WI-06 and the schema README.
- While the drafts were in flight, the user answered O-1..O-4, E, F and C and the WI-03 rebalance. These answers were recorded as inbox decisions (15:02 to 15:03) but not applied to the docs before Elrond reviewed them (15:03).
- Elrond REJECTED with 10 required changes. The core content passed: schemas, examples, HunkRef vectors, coverage invariants and .gitignore.
- The 10 changes fall into three groups:
  (a) Stale against user decisions: R1, R2, R3, R10 (O-1/O-3/O-4 still shown as open, scoring rules blocking the approved judge, WI-14 out of date, WI-R3 assuming a remote).
  (b) Cross-doc inconsistency between the authors: R4 (">=" vs "after"), R6 (gh token), R7 (group:// scheme), R8 (fixture paths, owners), R9 (threat mitigations with no work item).
  (c) Internal mismatch inside one doc: R5 (test split vs detector split).
- Bilbo is revising. The original authors are locked out.

2. Root cause
- No integration step. Parallel authoring was fine, but reconciliation went one way only: Faramir reconciled against Gandalf, and Gandalf then changed WI-06 afterwards (R4). Neither author re-checked the other's docs at the end.
- No freshness gate. Nothing required authors to re-read decisions/inbox before handing back. The user's answers arrived mid-flight and the docs went to review unchanged. Most of the rejection is group (a).
- No traceability. Threat-model mitigations and spec tests did not map to work items and detectors (R5, R9). Nobody could see gaps without reading every doc in full, so the reviewer found them.
- Contributing factor: the coordinator sent the set to review immediately after logging the user's answers, without routing those answers back to the authors.

3. Actions for the build phase (max 3)
A1. Freshness gate before review. Owner: Squad coordinator. Before spawning a reviewer, the coordinator lists decisions/inbox entries newer than the work's start. If any touch the artefacts under review, it routes them back to the author(s) first. Authors state "inbox re-read at <timestamp>" in their hand-back.
A2. Author-owned cross-artefact consistency pass. Owner: the lead author of each work item (Gandalf for multi-author design sets). For any change that touches more than one doc or contract, one named author does a final pass across every touched artefact after the last amendment from any author. The pass checks shared terms, paths, URI schemes, comparison operators, owners and secrets handling. Any later amendment re-opens the pass. This runs before review, not instead of it.
A3. Traceability check in the hand-back. Owner: Faramir for security mitigations and tests; the work-item author for code. Every M0/M1 mitigation, spec test and acceptance criterion maps to exactly one work item and component (mitigation -> WI, test -> detector/WI). Acceptance criteria must be testable in the current environment (no remote-dependent checks while ADR Q2 is open). Elrond rejects any hand-back that lacks the mapping.

Open item carried from the review: R4 asks Gandalf to record the WI-06 ">=" (at or after T) amendment via squad_decide. This is a decision record, not a doc edit, so the lockout does not block it. It is pending coordinator go-ahead.

### 2026-12-09: Post-review rule amended to ">=": a commit is eval-only if its author or committer date is at or after T, compared as UTC instants

#### 2026-12-09T15-12-32: Post-review rule amended to ">=": a commit is eval-only if its author or committer date is at or after T, compared as UTC instants
**By:** Bilbo
**What:** Post-review rule amended to ">=": a commit is eval-only if its author or committer date is at or after T, compared as UTC instants
**References:** gandalf, faramir, gimli, elrond, docs/M0-plan.md WI-06, docs/security/threat-model.md T-EV-2
**Why:** Amends "Post-review commits are eval-only" (Gandalf, 2026-12-09), which said "after the first review event" (> T).

New wording, used everywhere (docs/M0-plan.md WI-06 and WI-07, docs/security/threat-model.md T-EV-2 and the section 6 checklist): a commit is eval-only if its author date OR its committer date is at or after T, compared as UTC instants. T is unchanged: the earliest of every review's submittedAt (any state, any author, bots included) and every inline review comment's createdAt. Pending reviews with a null submittedAt do not count; dismissed reviews do.

Why: timestamps have one-second resolution, so ties are possible, and a tie should err towards eval-only (the safe direction for evaluation integrity). Faramir suggested this tightening in "Post-review commits eval-only ...: AGREE" (optional tightening 2). Gandalf had already made the change in M0-plan WI-06, but decisions.md, T-EV-2 and the checklist still said "after"/"later than"; Elrond's R4 asked for it to be recorded. This entry implements that change and records it; it does not change the rule beyond ">=" and the pending/dismissed clarification Faramir proposed.

Test: WI-06 acceptance (f) now includes a commit timestamped exactly at T (eval-only) and equal instants in different UTC offsets.

### 2026-12-09: M0 secret scan is gitleaks, run in CI and locally over git content only; replaces "push protection and Aikido" in WI-R3 acceptance

#### 2026-12-09T15-12-37: M0 secret scan is gitleaks, run in CI and locally over git content only; replaces "push protection and Aikido" in WI-R3 acceptance
**By:** Bilbo
**What:** M0 secret scan is gitleaks, run in CI and locally over git content only; replaces "push protection and Aikido" in WI-R3 acceptance
**References:** faramir, gimli, samwise, elrond, docs/adr/ADR-0001-solution-layout-and-stack.md section 8, docs/M0-plan.md WI-01 WI-R3
**Why:** Implements Elrond's R10: WI-R3's "GitHub push protection and Aikido raise nothing" could not be tested because no GitHub remote exists yet.

Choice: gitleaks (MIT). Recorded in ADR-0001 section 8 and M0-plan WI-01/WI-R3. Faramir confirms at WI-15 sign-off on the WI-01 PR.
- CI: pinned gitleaks CLI, checksum-verified download, `gitleaks git --redact`; any finding fails the build. Not gitleaks-action, which needs a licence key for organisation repositories (that would put a secret into CI).
- Locally: same pinned version via a documented script; `gitleaks git --staged --redact` as an optional pre-commit hook, full history before push.
- Scans git content only, never the working tree, so it never reads fixtures/raw/ or .prtool/. --redact keeps matched values out of output.
- .gitleaks.toml with default rules; no allowlist entry without Faramir's sign-off.
- GitHub push protection is added when the remote exists; it is not an M0 criterion.

### 2026-12-09: M0 design set re-review: REJECT. R1-R10 are all cleared, but 5 new required changes: git fallback scope, test-to-WI mapping, unmapped M0 mitigations, an unowned key provider, and an unrecorded config-read narrowing

#### 2026-12-09T15-17-52: M0 design set re-review: REJECT. R1-R10 are all cleared, but 5 new required changes: git fallback scope, test-to-WI mapping, unmapped M0 mitigations, an unowned key provider, and an unrecorded config-read narrowing
**By:** Elrond
**What:** M0 design set re-review: REJECT. R1-R10 are all cleared, but 5 new required changes: git fallback scope, test-to-WI mapping, unmapped M0 mitigations, an unowned key provider, and an unrecorded config-read narrowing
**References:** bilbo, gandalf, faramir, galadriel, gimli, samwise, docs/M0-plan.md, docs/adr/ADR-0001-solution-layout-and-stack.md, docs/security/threat-model.md, docs/security/redaction-spec.md, decisions/inbox/gandalf-retro-m0-design-set-reject-stale-and-cross-doc-inconsistent-text-reached-review.md
**Why:** Verdict: REJECT (re-review of Bilbo's uncommitted revision against baseline 5087091).

What passed:
- R1-R10 are all cleared as specified. R1: O-1/O-3/O-4 recorded with their conditions, O-2 resolved, deny rules recorded. R2: the Scoring/Scoring.Judge split is consistent across ADR §4, WI-01(d) and M0-plan §7. R3: WI-14 and Q-M0-3 are updated, and the O-1 switch has an M1 forward note owned by Galadriel. R4: ">=" is used in WI-06, WI-07, T-EV-2 and the §6 checklist, and Bilbo's decision records it. R5: the R1/R2 test split now matches the detector split. R6: test 39 is fixed. R7: group:// is added. R8: paths and owners are fixed. R9: CODEOWNERS is in WI-01 and .env.example is in WI-08. R10: WI-14 has acceptance criteria, and WI-R3 uses a local gitleaks scan.
- The user directives are reflected: O-1..O-4, the 5-PR gate, WI-03 moved to Legolas, F, and C.
- The schema files are unchanged. Both examples still validate (draft 2020-12, URN registry).
- Bilbo's additions are accepted on their merits: Authoring->Redaction (not Scoring), WI-15 covering WI-01, WI-06 (g)/(h), and gitleaks as a pinned CLI. The process-environment-only narrowing is also accepted on its merits, but it must be recorded (RR5).

Required changes:
RR1 (M0-plan WI-07; ADR §2/Q5; threat-model §1.2, T-CR-7, T-PII-2). Directive E says "fetch the base and head commits". The primary recipe is a full-history blobless clone (--bare --filter=blob:none). That stores every commit object in the repo, including all author and committer emails and messages. It breaks fixture-policy item 2 (emails dropped before disk) and threat-model §1.1 (no whole-repo export), and no recorded exception covers it. To clear: make the recipe an empty bare repo plus `git fetch --depth=1 --filter=blob:none <allowlisted url> <mergeBaseSha> <headSha>`. The merge base comes from the gh compare API, which WI-07 already calls. State in §1.2 and T-PII-2 that the two fetched commit objects carry emails, stay under .prtool/git (0700) and are purged. Add a WI-07(d) fake-runner assertion that the fetch argv has --depth=1 and exactly those SHAs.
RR2 (M0-plan WI-R1, WI-09, WI-14; retro A3). Test mapping is not one-to-one, and some criteria cannot be tested at delivery. (i) Test 37 is in WI-R1 acceptance and in WI-09(c). It needs the HTTP client and cache, so remove it from WI-R1. This was already in the baseline and I missed it in R5. (ii) Test 28 is in WI-R2 acceptance and in WI-14(b). WI-14 blocks WI-R1, so test 28 cannot pass when WI-14 is delivered. Remove it from WI-14(b). (iii) WI-14(b) uses gitleaks, which WI-01 delivers, but WI-14 says "Depends on: none". Add WI-01. (iv) WI-09(d) uses the WI-07s pipeline but does not depend on WI-07s. Add the dependency in the WI and in the lane graph.
RR3 (threat-model T-PII-1, T-PI-4, T-EG-1; retro A3). These mitigations are marked M0 but have no M0 work item. T-PII-1's "pre-commit or CI check that fails on fixtures/raw/ paths (M0 backlog)": add it to WI-01, for example a CI step that fails when a tracked file under fixtures/ is outside synthetic/ or README.md, or reclassify it. T-PI-4 fences and T-EG-1's author-visible prompt builder and per-request cap are M1, because M0 has no prompt builder. Split When: Bugbot stripping is M0 (WI-06), the per-run cap is M0 (WI-09), and the rest is M1 with a §7 forward note. Alternatively, add a per-request cap to WI-09.
RR4 (M0-plan; redaction-spec §1.6, §2; T-PII-4). The file-backed IRedactionKeyProvider in PrTooling.Cli has no work item. It creates .prtool/redaction.key (32 random bytes, 0600). WI-07s placeholder ids and WI-09 need it. Assign it to one WI, WI-07s being the first consumer. Acceptance: the key is created on first use with mode 0600 under a 0700 .prtool, reused on the next run, and an unreadable key fails closed. The key value appears in no output.
RR5 (decisions.md "Egress and credential guardrails" vs ADR Q3, WI-08, T-CR-5). The decision still says "reading another tool's config is opt-in, limited to a single field". The docs now say prtool never parses settings files and that doing so "would need a new decision". The narrowing is sound, but it is unrecorded and contradicts the decision. To clear: Bilbo records a squad_decide amending that clause.

Lockout: under strict reviewer protocol, the coordinator decides whether Bilbo may revise again or a new successor is needed. Advisories are in the review report.
**Superseded (2026-12-09):** RR1-RR5 all cleared per Elrond's third review below. The M0 design review is closed by the user override; see "User override: M0 design set approved ..." below.

### 2026-12-09: prtool reads only its own process environment and never parses another tool's settings files; amends the "Egress and credential guardrails" clause on reading another tool's config

#### 2026-12-09T15-22-47: prtool reads only its own process environment and never parses another tool's settings files; amends the "Egress and credential guardrails" clause on reading another tool's config
**By:** Gimli
**What:** prtool reads only its own process environment and never parses another tool's settings files; amends the "Egress and credential guardrails" clause on reading another tool's config
**References:** faramir, bilbo, elrond, galadriel, docs/adr/ADR-0001-solution-layout-and-stack.md Q3, docs/M0-plan.md WI-08, docs/security/threat-model.md T-CR-5, decisions/inbox/elrond-m0-design-set-re-review-reject-r1-r10-are-all-cleared-but-5-new-required-changes.md
**Why:** Amends "Egress and credential guardrails for M0" (Faramir, 2026-12-09). That decision said: "The key comes from an env var first; reading another tool's config is opt-in, limited to a single field, and never copied anywhere." That clause is replaced.

New rule: prtool reads its LLM configuration (ANTHROPIC_BASE_URL, ANTHROPIC_CUSTOM_HEADERS, ANTHROPIC_MODEL / ANTHROPIC_DEFAULT_*_MODEL, and any other value) only from its own process environment. It never parses Claude Code's, Copilot's or any other tool's settings files, not even one field, opt-in or not. Changing this needs a new recorded decision (threat model T-CR-5).

How values reach prtool: the user runs prtool from a Claude Code session, which passes its ANTHROPIC_* environment on to the commands it starts. ANTHROPIC_CUSTOM_HEADERS must never be put in a plaintext dotfile (.zshrc, .bashrc, .profile, .env or similar). The credential-handling rules in the original decision are unchanged (never logged, cached, captured, written to disk or to .squad/).

Provenance: Bilbo made this narrowing in his revision (docs/adr/ADR-0001 Q3, docs/M0-plan.md WI-08, docs/security/threat-model.md T-CR-5). Elrond accepted it on its merits in the re-review but required it to be recorded (RR5). Gimli records it as the assigned successor; this entry does not change the rule beyond what Bilbo wrote and Elrond accepted, plus the A7 note on how the values reach prtool.

Why: parsing another tool's settings file widens what prtool can read (those files can hold other secrets), couples prtool to another tool's file format, and makes it easy to copy credentials into project state. The process environment is the narrowest input that satisfies user decision C.

### 2026-12-09: Amend fixture-handling item 2: git fallback's two commit objects are the sole exception to "emails dropped before disk"

#### 2026-12-09T15-24-39: Amend fixture-handling item 2: git fallback's two commit objects are the sole exception to "emails dropped before disk"
**By:** Squad (coordinator, implementing user directive E + Elrond RR1)
**What:** Amend fixture-handling item 2: git fallback's two commit objects are the sole exception to "emails dropped before disk"
**References:** docs/M0-plan.md WI-07, docs/security/threat-model.md T-PII-2, faramir, gimli, elrond
**Why:** This amends item 2 of Faramir's "Fixture handling policy" decision ("emails dropped before anything is written to disk").

There is one exception. When the user-approved git fallback runs (directive E: gh truncated the diff), prtool fetches exactly two commit objects: the merge base and the head. It uses `git fetch --depth=1 --filter=blob:none` into an empty bare repo under `.prtool/git` (0700). Those two commit objects carry author and committer emails inside git's object store. They are never copied into snapshot JSON, never sent to the LLM and never committed, and `prtool purge` deletes them.

Everything else is unchanged: snapshot files still drop emails before they are written.

Sources: Elrond's RR1 clearing condition, as implemented by Gimli in docs/M0-plan.md WI-07 and in threat-model §1.1 and T-PII-2.
**Amended (2026-12-09):** the two-commit boundary is also enforced on reads (object arguments rooted at the two SHAs only, `GIT_NO_LAZY_FETCH=1` on every call except the fixed-recipe diff) as a WI-07 build acceptance item; see "User override: M0 design set approved ..." (R3-1) below.

### 2026-12-09: M0 design set third review: REJECT. RR1-RR5 are all cleared and A2-A7 are adopted cleanly, but 3 new required changes: the lazy-fetch hole in the git fallback, WI-08's redactor dependency and the ownership of the llm ping key, and test 40 mapping

#### 2026-12-09T15-29-09: M0 design set third review: REJECT. RR1-RR5 are all cleared and A2-A7 are adopted cleanly, but 3 new required changes: the lazy-fetch hole in the git fallback, WI-08's redactor dependency and the ownership of the llm ping key, and test 40 mapping
**By:** Elrond
**What:** M0 design set third review: REJECT. RR1-RR5 are all cleared and A2-A7 are adopted cleanly, but 3 new required changes: the lazy-fetch hole in the git fallback, WI-08's redactor dependency and the ownership of the llm ping key, and test 40 mapping
**References:** gimli, faramir, galadriel, samwise, squad, docs/M0-plan.md, docs/security/threat-model.md, docs/security/redaction-spec.md, docs/adr/ADR-0001-solution-layout-and-stack.md
**Why:** Verdict: REJECT (third review of Gimli's uncommitted revision against baseline 5087091).

Passed:
- RR1: cleared. The recipe is an empty bare repo plus `fetch --depth=1 --filter=blob:none <url> <mergeBase> <head>`, with the merge base from gh compare. §1.1 item 2 and T-PII-2 state the email exception. WI-07(d) asserts the argv. The coordinator's amendment records the exception.
- RR2: cleared. Test 37 is only in WI-09(c). Test 28 is only in WI-R2. WI-14 depends on WI-01. WI-09 depends on WI-07s, and the lane graph shows it.
- RR3: cleared. The fixtures path CI check is in WI-01 with test (h). The When fields of T-PI-4 and T-EG-1 are split, and §7 has forward notes.
- RR4: cleared. The key provider is in WI-07s with acceptance (d).
- RR5: cleared. Gimli's decision is recorded, and ADR Q3, WI-08 and T-CR-5 cite it.
- A2-A7: adopted with no new contradictions.
- Gimli's additions: the email exception is named in WI-07 and §1.1. The key is loaded before fetch writes anything. The WI-07 reject list, the (d) tests and T-CR-7 match.

Empirical check (local file:// repo, git 2.54, scratchpad, deleted afterwards): the primary recipe works without the build-phase fallback. git itself writes `remote.<url>.promisor` during the fetch, and `git diff` fetches the needed blobs lazily. The store held exactly 2 commits and 2 trees. BUT `git cat-file -t <otherSha>` or `git show <otherSha>` then silently fetched a third commit, with its author email, from the promisor remote. `GIT_NO_LAZY_FETCH=1` blocked it.

Required changes:
R3-1 (M0-plan WI-07; threat-model T-CR-7, §6 checklist; ADR Q5). The two-commit boundary in directive E and in the coordinator's "sole exception" amendment is enforced only on the fetch argv. The allowlisted local reads (`rev-parse`, `cat-file`, `show`, and `diff` beyond the two SHAs) take unconstrained object arguments. In a partial clone, naming any other SHA lazily fetches it, emails included. To clear: (a) the wrapper accepts only object arguments rooted at the two SHAs (`<sha>`, `<sha>:<path>`, `<sha>^{tree}`), and `diff` only between the two. (b) `GIT_NO_LAZY_FETCH=1` (or `--no-lazy-fetch`) is set on every invocation except the fixed-recipe diff, which needs blob lazy-fetch. (c) WI-07(d) fake-runner tests: a read naming a third SHA is rejected, and the env var is set on every non-diff call. (d) T-CR-7 and the §6 checklist say the same.
R3-2 (M0-plan WI-08, lane table, §5; redaction-spec §1.6/§2). WI-08 "depends on WI-01 and the WI-R1 types", but acceptance (b) (test 39) and (c) (`llm ping`) need a RedactedText. Only the WI-R1 engine can construct one (internal ctor), so they cannot pass when WI-08 is delivered on types alone. In addition, the switch of `llm ping` from an ephemeral in-memory key to the WI-07s provider has no owner, and redaction-spec §2 still says the key is always the file key. To clear: (a) WI-08 acceptance depends on the WI-R1 engine; building can still start on the types. (b) Either `llm ping` always uses an ephemeral in-memory key, recorded as the one exception in redaction-spec §1.6/§2 (constant prompt, no ids emitted, no key file written), or WI-07s owns the switch, with an acceptance check.
R3-3 (M0-plan WI-R3, WI-01(d), WI-R1, §4 table; retro A3). Test 40 has no unambiguous acceptance home. WI-R3 writes it but depends only on WI-01, and its RedactedText-shape clauses need WI-R1. Its Authoring, Llm-string-overload and Redaction IVT/BCL-only clauses are the same rules that WI-01(d) already accepts. To clear: map each clause to one WI. For example, the ADR §4 clauses are accepted under WI-01(d) and the RedactedText construction clauses under WI-R1 (add "40 (construction clauses)" to its list). Also add WI-08 to the §4 row "tests 1-40 green", because WI-08 accepts test 39.

Open points classified:
1. `--filter` on a bare URL: advisory. It works locally (see above), and the fallback is unnecessary. GitHub's SHA-want behaviour remains a build-phase check.
2. CODEOWNERS placeholder: advisory. Pending the user, and it is tracked.
3. decisions.md "after T", and the old config-read clause: advisory, Scribe merge.
4. PLAN.md §4.4 path: advisory. It is the user's document, and ADR §2 records the deviation.
5. The Exp 5/6 head-checkout forward note: advisory. When Exp 5/6 starts, it needs its own decision, because a clone would also hold commit emails beyond the "sole exception".
Other advisories are in the report.

Lockout: m0-design and m0-security stay locked to their earlier authors. The coordinator decides whether Gimli revises again.
**Overridden (2026-12-09):** the user approved the M0 design set over this REJECT; R3-1..R3-3 are carried as build-phase acceptance items, not dropped. Open point 2 (CODEOWNERS placeholder) is answered by the user directive below; open point 3 is handled by this merge. See "User override: M0 design set approved ..." and "CODEOWNERS placeholder accepted for M0 ..." below.

### 2026-12-09: CODEOWNERS placeholder accepted for M0; prtool runs from a Claude Code session

#### 2026-12-09T15-29-37: CODEOWNERS placeholder accepted for M0; prtool runs from a Claude Code session
**By:** Squad (user directive)
**What:** CODEOWNERS placeholder accepted for M0; prtool runs from a Claude Code session
**References:** docs/M0-plan.md WI-01 WI-08, gimli, galadriel
**Why:** User answers on 2026-12-09:
(1) CODEOWNERS may keep the placeholder owner `@OWNER-PENDING-USER-TO-NAME` for now. WI-01(g) is accepted with the placeholder, and the real owner gets named before branch protection or CODEOWNERS enforcement is turned on with the GitHub remote.
(2) prtool runs from a Claude Code session, which passes ANTHROPIC_BASE_URL, ANTHROPIC_CUSTOM_HEADERS and ANTHROPIC_MODEL through. The user will not export them in a plaintext dotfile.

### 2026-12-09: User override: M0 design set approved after Elrond's 3rd REJECT; R3-1..R3-3 become build-phase acceptance items; build starts

#### 2026-12-09T17-26-11: User override: M0 design set approved after Elrond's 3rd REJECT; R3-1..R3-3 become build-phase acceptance items; build starts
**By:** Squad (user directive)
**What:** User override: M0 design set approved after Elrond's 3rd REJECT; R3-1..R3-3 become build-phase acceptance items; build starts
**References:** elrond third review, docs/M0-plan.md WI-07 WI-08 WI-R3 WI-01 WI-R1, gimli, galadriel, samwise
**Why:** On 2026-12-09 the user approved the M0 design set (docs/M0-plan.md, ADR-0001, docs/schema/*, docs/security/*, .gitignore, .gitattributes) over Elrond's third-round REJECT. The override is recorded with `squad lockout override` (by: user). Elrond's R3-1, R3-2 and R3-3 are NOT dropped. They become acceptance criteria on the build work items:
- R3-1, on WI-07: git reads may name only the two fetched SHAs (`<sha>`, `<sha>:<path>`, `<sha>^{tree}`), and diff only between them. `GIT_NO_LAZY_FETCH=1` is set on every git call except the fixed-recipe diff. WI-07(d) tests that a read naming a third SHA is rejected. T-CR-7 and the §6 checklist get updated when WI-07 lands.
- R3-2, on WI-08: acceptance depends on the WI-R1 engine; building can still start against the types. `llm ping` always uses a temporary in-memory key (constant prompt, no ids emitted, no key file written), recorded in redaction-spec §1.6/§2 as the one exception.
- R3-3: test 40 is split. The ADR §4 reference checks go under WI-01(d) and the RedactedText construction checks under WI-R1. WI-08 is added to the §4 row "redaction-spec tests 1–40 green".
Elrond's third-round advisories are deferred to build: drop the remote-registration fallback, since --filter works against a bare URL; reword the file-mode claim for .prtool/git; cross-reference E1 to the email exception; test 38 builds its prompt in the harness.
On risk: the user asked why lazy-fetching extra commits matters. The coordinator explained that it is a data-minimisation and policy-consistency issue (engineer emails held on disk beyond the approved exception), and that the practical risk is low.

### 2026-12-09: Agents may commit on their own work-item branches (user directive); merge-to-main gate and no-push are coordinator working rules

#### 2026-12-09T17-28-41: Agents may commit on their own work-item branches (user directive); merge-to-main gate and no-push are coordinator working rules
**By:** Squad (user directive for the commit clause only)
**What:** Agents may commit on their own work-item branches (user directive); merge-to-main gate and no-push are coordinator working rules
**References:** docs/M0-plan.md §1, all members
**Why:** User directive on 2026-12-09: agents may commit their work on their own work-item branches (`m0/wi-NN-<slug>`). Nothing is merged or pushed to main without Elrond's approval (WI-16), plus Faramir's sign-off where WI-15 applies. Pushing to any remote is still not authorised; there is no remote yet. Commits follow the threat-model per-PR checklist: no secrets, nothing from fixtures/raw or .prtool, and no real-snapshot-derived data. Commit messages end with the Co-Authored-By trailer. The approved-by-override M0 design docs, uncommitted until now, go in as the first separate commit on m0/wi-01-scaffold and reach main when WI-01 merges.
**Provenance (2026-12-10):** the user's own words were "yes, commit on the work-item branches"; only the commit clause is a user directive. "Nothing is merged or pushed to main without Elrond's approval" and "pushing to any remote is still not authorised" are coordinator working rules (no push without asking is also the host's default operating rule); the user has not stated them.

### 2026-12-09: System.CommandLine stays on 2.x for M0; Squad lockout records are committed

#### 2026-12-09T17-51-31: System.CommandLine stays on 2.x for M0; Squad lockout records are committed
**By:** Squad (user directive)
**What:** System.CommandLine stays on 2.x for M0; Squad lockout records are committed
**References:** ADR-0001 §5, gimli, .squad/governance/lockouts.json
**Why:** User directives on 2026-12-09: (1) PrTooling.Cli stays on System.CommandLine 2.x (currently 2.0.16), as ADR-0001 §5 says, even though 3.x exists. Moving to 3.x needs a new decision. This is the one recorded exception to the latest-stable pinning rule. (2) `.squad/governance/lockouts.json`, Squad's reviewer-lockout record, is committed to git so the review history is kept with the decisions.

### 2026-12-09: Request for Faramir's sign-off: gitleaks allowlist for the secret-handling skill docs (WI-01)

#### Request for Faramir's sign-off: gitleaks allowlist for the secret-handling skill docs (WI-01)

- **By:** Gimli, 2026-12-09
- **What:** .gitleaks.toml gains one `[[allowlists]]` entry: targetRules=["private-key"], condition AND, three paths (`.claude|.github|.squad/templates` + `/skills/secret-handling/SKILL.md`), and a match regex `^-----BEGIN [A-Z ]*PRIVATE KEY-----[A-Z `,|\[\]+-]*PRIVATE KEY-----$`.
- **Why:** the first history scan (gitleaks 8.30.1) reported 3 private-key findings, all from one markdown table row that documents header strings. There is no key material.
- **Check:** a scratch repo with a generated EC private key at the same path was still reported (1 leak).
- **Status:** ADR-0001 §8 requires Faramir's sign-off. WI-01 must not merge to main until this is recorded.

**Resolved (2026-12-09):** Faramir's WI-15 sign-off approves this allowlist entry as scoped. Any widening of its paths, rules or regex needs a new sign-off. See "WI-15 security sign-off for M0 WI-01 ..." (Faramir) below.

### 2026-12-09: WI-15 security sign-off for M0 WI-01 (commits 1e028c0, c316df2): SIGN-OFF. The gitleaks allowlist for the secret-handling SKILL.md header table is APPROVED as scoped

#### 2026-12-09T18-02-48: WI-15 security sign-off for M0 WI-01 (commits 1e028c0, c316df2): SIGN-OFF. The gitleaks allowlist for the secret-handling SKILL.md header table is APPROVED as scoped.
**By:** Faramir
**What:** WI-15 security sign-off for M0 WI-01 (commits 1e028c0, c316df2): SIGN-OFF. The gitleaks allowlist for the secret-handling SKILL.md header table is APPROVED as scoped.
**References:** gimli, elrond, docs/adr/ADR-0001-solution-layout-and-stack.md §4 §6 §8, docs/security/threat-model.md §6 T-SC-1 T-SC-3 T-PII-1 T-CR-1, docs/security/redaction-spec.md §4 test 40, decisions/inbox/gimli-gitleaks-allowlist-secret-handling-skill.md, .gitleaks.toml
**Why:** Verdict: SIGN-OFF for WI-01 (diff 1799784..c316df2, branch m0/wi-01-scaffold). There are no required changes. Elrond's general gate (WI-16) still applies.

Allowlist decision (ADR-0001 §8): APPROVED. The `[[allowlists]]` entry in .gitleaks.toml is targetRules=["private-key"], condition=AND, path regex anchored to exactly .claude|.github|.squad/templates + /skills/secret-handling/SKILL.md, and regexTarget=match with `^-----BEGIN [A-Z ]*PRIVATE KEY-----[A-Z `,|\[\]+-]*PRIVATE KEY-----$`. A real key match cannot satisfy it: a PEM body has newlines, base64 has lowercase letters, digits, '/' and '=', and the regex is case-sensitive. Tested with gitleaks 8.30.1 (pinned, checksum-verified install) in throwaway repos in the scratchpad, using generated RSA, EC and OpenSSH keys:
- The table row alone at each of the 3 paths gives 0 findings. Without the allowlist it gives 1 finding, so the entry is doing the work.
- The row followed by a multi-line RSA key, and the row followed by a single-line key: the key is reported and the row stays suppressed.
- A key inlined into the table row on one line: reported.
- An EC key, alone and before the row: reported.
- An OpenSSH key at the .squad/templates path: reported.
- The same row at docs/SKILL.md and at a nested .claude/skills/secret-handling/sub/SKILL.md: reported, so the path scoping holds.
- A lowercased row: reported (fails safe).
Any future widening of the paths, rules or regex needs a new sign-off. The "PENDING: Faramir's sign-off" comment in .gitleaks.toml should be changed to point at this decision before merge. That is documentation only and needs no re-review.

Supply chain (T-SC-1, T-SC-3):
- The gitleaks 8.30.1 SHA-256 values in eng/gitleaks.pin match the official checksums file, re-fetched independently today.
- Install fails closed. A tampered pin exits 2 with no binary and no temp directory left behind. A missing platform pin exits 2. Scanning without a binary exits 2.
- The action SHAs match `git ls-remote` for checkout v7.0.1 (3d3c42e5), setup-dotnet v6.1.0 (0f4a354d) and upload-artifact v7.0.2 (cf430e03).
- CPM with transitive pinning, lock files in every project, locked restore (`--locked-mode` and RestoreLockedMode under GITHUB_ACTIONS), NuGetAudit all/low with warnings as errors, and nuget.config with `<clear/>`, nuget.org only and source mapping are all in place.
- CODEOWNERS covers global.json, the props files, nuget.config, lock files, workflows, .gitleaks.toml, eng/, .gitignore, .gitattributes, CODEOWNERS and the architecture tests. The placeholder owner was approved by the user.

CI hardening:
- `permissions: contents: read`, `persist-credentials: false` and `fetch-depth: 0`.
- No secrets, no pull_request_target, no workflow_run and no github.event interpolation. The only `${{ }}` values in run/env are runner.temp and github.ref (concurrency).
- No gh and no LLM calls.

OTel policy (Gimli's hardening): CONFIRMED as policy. OTEL_EXPORTER_OTLP_ENDPOINT is honoured only as an absolute http(s) URI with no user info and a loopback host (localhost or a loopback IP). Anything else is ignored, and the warning names the variable without echoing the value. Tests cover a non-loopback host, a private IP, ftp, a malformed value and user info, the last built at runtime. With no exporter requested, no SDK provider is created. Spans carry only the command name and exit code.

install() recursion fix: CORRECT. The function is renamed to do_install, it calls `command install`, and it uses an EXIT trap so cleanup also runs on the exit-2 paths (verified). A real install completed in about 1 second. ShellScriptTests is an adequate regression guard: it rejects any eng/*.sh function named after a known command or anything in the standard bin directories, and it has detector self-tests.

Fixtures check (T-PII-1): it reads the git index only, fails closed outside a repository, matches case-insensitively (icase), and is tested against a temporary repository.

Test 40 reference clauses (WI-01(d)) are present and green. Redaction is BCL-only: no package, assembly or project references, and a metadata scan finds no I/O types. Redaction's InternalsVisibleTo is limited to Redaction.Tests, checked on both the assembly and the csproj. The Llm public surface has no raw-text entry points, and the detector has a self-test. The RedactedText construction clauses stay with WI-R1 per R3-3.

Local run: gitleaks history scan of 5 commits found no leaks. Locked restore, build with -warnaserror and tests all succeeded: 134 tests, 0 failed, 15 skipped (M1 rules).

Advisories (non-blocking; owners in brackets):
A1 [Gimli]: WorkflowTests should also assert `persist-credentials: false` and forbid `pull_request_target`, `workflow_run` and `${{ github.event` in the workflow. Today these hold by inspection only.
A2 [Gimli]: CODEOWNERS should add `**/nuget.config` (a nested config can add package sources), `**/Directory.Packages.props`, `**/Directory.Build.targets`, `**/global.json` and `/.config/` (dotnet-tools.json).
A3 [Galadriel, before WI-08 adds real Llm types]: LlmPublicSurfaceTests uses DeclaredOnly and checks parameters only. It misses inherited public members, for example a public type deriving from M.E.AI DelegatingChatClient without overriding, and public members that return a raw-text-accepting client such as IChatClient. Close both gaps before the Llm surface exists.
A4 [Gimli]: require_binary verifies the version string but not the binary hash. The local .prtool/tools binary could be swapped. CI installs fresh each run. Low risk.
A5 [Gimli]: PurityTests accepts any assembly named System.*, so a third-party System.* package injected through a Directory.Build.props or targets file, rather than the csproj, would pass. Low risk.
A6: name the real CODEOWNERS owner, and enable required code-owner review and branch protection when the remote exists. This was already recorded and is still open.

Resolves Gimli's "Request for Faramir's sign-off: gitleaks allowlist for the secret-handling skill docs (WI-01)" above, and meets condition C3 of Elrond's WI-01 review below.

### 2026-12-09: WI-16 review of M0 WI-01 (commits 1e028c0, c316df2): REJECT, 1 required change (W1-R1: the prtool command does not exist). Gimli is locked out of the revision; Legolas is the proposed reviser

#### 2026-12-09T18-03-42: WI-16 review of M0 WI-01 (commits 1e028c0, c316df2): REJECT, 1 required change (W1-R1: the prtool command does not exist). Gimli is locked out of the revision; Legolas is the proposed reviser.
**By:** Elrond
**What:** WI-16 review of M0 WI-01 (commits 1e028c0, c316df2): REJECT, 1 required change (W1-R1: the prtool command does not exist). Gimli is locked out of the revision; Legolas is the proposed reviser.
**References:** gimli, legolas, faramir, docs/M0-plan.md WI-01, docs/adr/ADR-0001-solution-layout-and-stack.md, docs/security/threat-model.md §6
**Why:** Verdict: REJECT (WI-16 gate, M0 WI-01 scaffold and CI, author Gimli, branch m0/wi-01-scaffold, commits 1e028c0 and c316df2).

Verified independently:
- In the working tree and in a fresh --no-local clone at c316df2, these all pass: `dotnet restore --locked-mode`, `dotnet build -c Release -warnaserror` (0 warnings), `dotnet test` (134 total, 119 passed, 15 skipped; the skips are M1 rules for projects that do not exist yet) and `dotnet format --verify-no-changes`.
- The exact CI test command (TRX and cobertura) runs and writes its artefacts.
- eng/check-fixtures-paths.sh passes.
- `eng/gitleaks.sh history` scanned 5 commits and found no leaks; `staged` found no leaks.
- Mutation demonstrations, each reverted, with the tree clean afterwards:
  - Adding GitHub->Llm fails Direct_project_references_are_on_the_allowlist ("PrTooling.GitHub must not reference PrTooling.Llm (ADR-0001 §4)").
  - Renaming do_install back to install() in eng/gitleaks.sh fails ShellScriptTests.No_function_shadows_a_command.
  - Misformatting CoreTelemetry.cs makes `dotnet format --verify-no-changes` report WHITESPACE errors. This is (c).
- The action SHAs match their tags according to `git ls-remote`: checkout v7.0.1 = 3d3c42e5, setup-dotnet v6.1.0 = 0f4a354d, upload-artifact v7.0.2 = cf430e03.
- The DependencyRules table matches ADR-0001 §4, including every rule listed under WI-01(d) and the test-40 reference clauses (R3-3).
- Threat-model §6 checklist: no failures among the items that apply to WI-01.
- System.CommandLine is on 2.0.16, the CODEOWNERS placeholder is accepted, and the commits are on a WI branch.

REQUIRED W1-R1:
- What fails: the M0-plan WI-01 deliverable "`prtool --version` with an OpenTelemetry skeleton", and ADR-0001 §2 ("`prtool` host").
- Problem: no `prtool` command exists. The apphost is `PrTooling.Cli`. In src/PrTooling.Cli/PrTooling.Cli.csproj, `<ToolCommandName>prtool</ToolCommandName>` has no effect, because it applies only with PackAsTool, and Directory.Build.props sets IsPackable=false. The tests call CliApp.RunAsync directly, so nothing exercises the real command name.
- Any one of these clears it:
  - (a) Make `prtool` real. Either make Cli a packable tool (PackAsTool=true, IsPackable=true for Cli only), or name the apphost prtool. If the apphost is renamed, keep the Architecture.Tests name-to-assembly mapping and BuildOutputPath correct.
  - (b) Record a decision that in M0 `prtool` means `dotnet run --project src/PrTooling.Cli --`, document it (eng/README or a root README), and remove the inert ToolCommandName.
- Either way, add a test or a CI step that runs the built command with --version.

Conditions on a later APPROVE (outside the author's control):
- C1: (a) CI is green on the first GitHub Actions run once the remote exists. That run also confirms the action inputs on checkout v7, setup-dotnet v6 and upload-artifact v7 (open item 2).
- C2: (c) The PR description shows the misformat demonstration. My local demonstration above may be cited.
- C3: (i) Faramir's sign-off is recorded in .squad/decisions, covering the gitleaks choice and configuration, the private-key allowlist entry in .gitleaks.toml, CODEOWNERS coverage and the fixtures path check. The "PENDING" comment in .gitleaks.toml is then updated. If Faramir asks for changes, those changes return to WI-16.

Open-item classification:
- Items 1 to 3: conditions C1 to C3.
- Item 4, loopback-only OTLP: advisory. It matches ADR §6's "local collector".
- Item 5, the System.Environment ban: advisory. It is consistent with "pure" and also blocks platform-dependent NewLine in canonical output.

Advisories (non-blocking):
- A-1: Record the loopback-only OTLP narrowing as a decision, or as a line in ADR §6. A collector in a container network on a non-loopback hostname is refused.
- A-2: Add a comment to PurityTests explaining the System.Environment ban ("use \n, not Environment.NewLine"). Consider also banning System.Console.
- A-3: In eng/gitleaks.sh, add `--proto-redir '=https'` and `--max-time` to curl. The checksum remains the real control.
- A-4: The Cli uses the OpenTelemetry core SDK, not the OpenTelemetry.Extensions.Hosting package that ADR §5 lists. That is fine until Hosting is wired, but that WI should switch packages or the ADR should be amended.

Lockout: Gimli may not revise this artifact. Proposed reviser: Legolas.

**Superseded (2026-12-09):** this REJECT is superseded by Elrond's APPROVE on re-review of Legolas's revision. W1-R1 is cleared and C3 is met. C1 (first green GitHub CI run) and C2 (the (c) misformat demo in the PR description) are still open. See "WI-16 re-review of M0 WI-01 (c316df2..d787c84, Legolas revision): APPROVE ..." (Elrond) below.

### 2026-12-09: WI-16 re-review of M0 WI-01 (c316df2..d787c84, Legolas revision): APPROVE. W1-R1 cleared, no regressions, lock regeneration and drift guard correct

#### 2026-12-09T18-13-27: WI-16 re-review of M0 WI-01 (c316df2..d787c84, Legolas revision): APPROVE. W1-R1 cleared, no regressions, lock regeneration and drift guard correct.
**By:** Elrond
**What:** WI-16 re-review of M0 WI-01 (c316df2..d787c84, Legolas revision): APPROVE. W1-R1 cleared, no regressions, lock regeneration and drift guard correct.
**References:** WI-01, WI-16, W1-R1, Legolas, Gimli, Faramir, ADR-0001
**Why:** Verdict: APPROVE. No required changes.

(a) W1-R1 is cleared. Cli sets AssemblyName=prtool and the ToolCommandName element is removed. In a fresh clone of d787c84, `src/PrTooling.Cli/bin/Release/net10.0/prtool --version` prints `0.1.0+d787c845552f636f7d0f76bfa82599ee5bb289a2` and exits 0. The build output contains no PrTooling.Cli apphost. PrtoolExecutableTests starts the real apphost with no shell, and it fails when AssemblyName is removed (mutation M1).

(b) No regression against WI-01 acceptance (a) to (i) or the ADR §4 rules. In a fresh clone, all four gates pass: locked restore, `build -c Release -warnaserror`, test (160 total, 145 pass, 15 skipped; the skips are the M1 projects that do not exist yet, unchanged from round 1) and `format --verify-no-changes`. The rules are keyed by project name and now map through RepoLayout.AssemblyName/ProjectForAssembly. Each rename mutation failed closed:
- M1, Cli AssemblyName removed: PrtoolExecutableTests failed, and so did three AssemblyNameTests.
- M2, Store renamed through a conditional AssemblyName in Directory.Build.props: Built_assembly_has_the_mapped_name failed, as did the Store reference rule, the Store leak guard and the lock-drift test.
- M4, Core renamed in its own csproj: Only_the_cli_renames_its_assembly failed. The purity and reference rules still evaluated the renamed assembly.
- M5, GitHub->Llm ProjectReference: Direct_project_references_are_on_the_allowlist failed.
The Redaction InternalsVisibleTo check still uses a fixed allowlist, so the rename does not affect it. CI builds Release and then runs `dotnet test --no-build -c Release`, so the apphost test finds its binary.

(c) The lock files are correct. Running `dotnet restore --force-evaluate` on d787c84 reproduces every committed packages.lock.json byte for byte. The stale GitHub->Llm entry is gone from both Cli and Architecture.Tests. The remaining PrTooling.Llm lock entries are legitimate, because the Cli references Llm. LockFileProjectGraphTests catches a stale lock dependency that locked restore lets through (M3: locked restore exit 0, guard FAIL), and its self-test also fails on that drift.

The working tree is clean. All mutations ran in a throwaway clone in the scratchpad, which has since been removed. The main tree's `git status` matches its pre-review state, with only the four pre-existing non-code modifications.

Conditions still open: C1 (the first green GitHub CI run) and C2 (the (c) reference-rule demo in the PR description). C3 is met by Faramir's WI-15 sign-off, which .gitleaks.toml now cites.

Advisories (non-blocking):
- A1: Drift_check_detects_an_undeclared_project_dependency asserts an exact substring layout of the Cli lock file (indentation and key order). A future NuGet formatting change or a new GitHub dependency will break this self-test even when no drift exists, so it fails noisily, not silently. Building the stale JSON with JsonNode would make it robust.
- A2: The self-test comment says "GitHub declares Core and Redaction only", which turns stale as soon as GitHub gains a reference.

Supersedes Elrond's WI-01 REJECT (W1-R1) above.

**Update (2026-12-10):** C1 is met (first green GitHub CI run on the fresh public history); C2 is still open. See "WI-01 C1 met ..." (coordinator) below.

