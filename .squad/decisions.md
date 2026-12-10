# Squad Decisions

## Active Decisions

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

### 2026-12-10: Public-repo hygiene: tracked content is generic; organisation specifics live only in gitignored docs/private/

#### 2026-12-10T09-20-34: Public-repo hygiene: tracked content is generic; organisation specifics live only in gitignored docs/private/
**By:** user, recorded by coordinator
**What:** Public-repo hygiene: tracked content is generic; organisation specifics live only in gitignored docs/private/
**References:** bilbo, gandalf, faramir, elrond, scribe
**Why:** **Date:** 2026-12-10. **Source:** user, verbatim intent (organisation name redacted): "src is for any user to connect to gh and do their own reviews, tests and docs should never directly refer to the [organisation's] test candidate PRs"; then "Yes go ahead with the cleaning, gitignored docs/private is fine".

**Rule (standing):**
1. Everything tracked in git (src, tests, eng, CI, docs, .squad) is generic. It never names the benchmark org/repo, its PR numbers or titles, internal hostnames (including the LLM gateway host), or internal people/teams.
2. Organisation-specific experiment material (benchmark repo, candidate PR list, M0 exit-gate PRs, gateway host, run results) lives only in `docs/private/` (gitignored) or other gitignored local files (specifics: docs/private/benchmark.md, local and untracked).
3. Code ships NO defaults for the repo allowlist or the LLM host. Both come from a gitignored local config file (`prtool.local.json`), with a committed generic `prtool.example.json`. Missing config fails closed with a clear message.
4. Tests and golden files use `fixtures/synthetic/` only.
5. The public GitHub repo (andrewjpoole/prtool, PUBLIC) gets a fresh single-commit history of the cleaned tree; the local pre-clean history is never pushed. Pushing still requires an explicit user instruction (coordinator working rule, host default).

**Why:** the public repo must not disclose private source details or internal infrastructure; the tool itself is generic.

### 2026-12-10: WI-00 public hygiene: BLOCK (2 required changes). Leak sweep clean; config-file trust anchor not threat-modelled and its location rule is underspecified

#### 2026-12-10T09-28-24: WI-00 public hygiene: BLOCK (2 required changes). Leak sweep clean; config-file trust anchor not threat-modelled and its location rule is underspecified.
**By:** faramir
**What:** WI-00 public hygiene: BLOCK (2 required changes). Leak sweep clean; config-file trust anchor not threat-modelled and its location rule is underspecified.
**References:** bilbo, scribe, gimli, gandalf, elrond, WI-00, WI-05
**Why:** Verdict: BLOCK. 2 required findings, 4 advisories, plus 6 conditions for the fresh-history push.

Passed checks:
- Leak sweep: the tracked files plus prtool.example.json (344 files) contain no org name, benchmark repo, gateway host or domain, internal RFC number, benchmark PR number, domain hint or work email.
- docs/private/** and prtool.local.json are git-ignored at any depth. The new .gitignore section matches the existing security section.
- Every removed value is preserved in docs/private/benchmark.md.
- The documented controls are unchanged: HTTPS only, host and repo allowlists, no env-var extension, redirects refused, read-only gh and git, fail closed.

F1 (BLOCK). WHAT: the threat model has no entry for prtool.local.json. WHY: this file is now the only trust anchor for the egress host allowlist and the repo allowlist, and it was moved from reviewed code to an unreviewed local file. Any process running as the user can add a host and redirect egress, including a coding agent acting on injected PR content. Before, that change needed a reviewed code edit. HOW: add a Tampering threat (for example T-CR-5) with these mitigations:
  (a) a fixed rule for where the file is found (F2);
  (b) refuse a symlink, or a file that group or other users can write;
  (c) print the allowlists in effect on every command that sends data out (they are not secret), and record the file's SHA-256 in the egress audit;
  (d) add Edit(./prtool.local.json) and Write(./prtool.local.json) to the deny list in .claude/settings.json.
  Alternatively, accept the residual risk explicitly and write down why.
F2 (BLOCK). WHAT: ADR-0001 §2.1 and M0-plan WI-05 say only that the file is read "at the repository root", without defining that root. WHY: if the root comes from the current directory or from git rev-parse, running prtool inside a benchmark checkout (the git fallback, or the Exp 5 head checkout) would load a prtool.local.json committed in the untrusted benchmark repo. That repo's content would then control both allowlists. HOW: define the root without using the current directory, for example the directory of the prtool solution or an explicit --config path. Refuse a file under fixtures/ or .prtool/. Add WI-05 test (e) for a planted file.

Advisories:
- A1: decisions.md records the user by their corporate-format handle. Consider plain "user".
- A2: the Cursor Bugbot mentions, plus PLAN §6's archetype table (it mirrors the private table row for row), are a mild fingerprint. The decision does not require removing them.
- A3: there is no automated leak guard. Add a local pre-commit, commit-msg and pre-push hook that reads its denylist from a git-ignored file under docs/private/. Configure GitHub push-protection custom patterns in the repo settings, not in committed files. Agents can read docs/private.
- A4: the .claude/settings.json change auto-approves git add, commit and switch for agents. This removes a human checkpoint, so pair it with A3. Push is still gated by a human.

Conditions for the fresh-history push:
- P1: all local commits carry the work-domain author and committer email. Set both to the GitHub noreply address for the public commit.
- P2: commit.gpgsign is on and a signing key is set. Check that the key's UID or comment does not contain the work email, or sign with a personal key.
- P3: build the public commit in a separate fresh repo, or on an orphan branch. Push with an explicit refspec only, never --all, --mirror or --tags. Never push the m0/* branches. Prefer not to add the public remote to the working repo; otherwise add a pre-push hook that rejects any ref whose root is not the public root.
- P4: copy .gitignore in before any git add. Check that git status --ignored shows docs/private and prtool.local.json as ignored.
- P5: rerun this sweep and gitleaks on the exact tree being committed.
- P6: tracked .squad files publish internal process, including the approval narrative O-1 to O-4. Confirm that the user accepts this; rule 1 says they are generic, not that they are private.

**Superseded (2026-12-10):** this BLOCK is superseded by Faramir's re-review SIGN-OFF below. F1 and F2 are cleared; push conditions P1-P6 still stand. See "WI-00 public hygiene re-review: SIGN-OFF ..." (Faramir).

### 2026-12-10: WI-16 review of WI-00 public hygiene (working tree vs d787c84): REJECT, 7 required changes (H1-H5 Bilbo, H6-H7 Scribe). Gimli's change is clean

#### 2026-12-10T09-28-59: WI-16 review of WI-00 public hygiene (working tree vs d787c84): REJECT, 7 required changes (H1-H5 Bilbo, H6-H7 Scribe). Gimli's change is clean.
**By:** Elrond
**What:** WI-16 review of WI-00 public hygiene (working tree vs d787c84): REJECT, 7 required changes (H1-H5 Bilbo, H6-H7 Scribe). Gimli's change is clean.
**References:** bilbo, scribe, gimli, faramir, docs/M0-plan.md WI-05 WI-08, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1, docs/security/threat-model.md T-AG-1 O-2, .squad/decisions.md
**Why:** Verdict: REJECT (WI-16 gate, WI-00 public hygiene, branch m0/wi-00-public-hygiene, uncommitted tree vs d787c84).

Verified: the decision inbox is empty. `dotnet test --solution PrTooling.slnx -c Release` gives 160 total, 145 passed, 15 skipped, 0 failed. A grep of all tracked and to-be-tracked files outside docs/private/ finds no org name, benchmark repo, gateway host, internal RFC, benchmark PR number or title, or domain identifier. The only exception is H7. docs/private/PLAN.md is byte-identical to HEAD:docs/PLAN.md. docs/private/benchmark.md maps every removed fact. The 12 word-level replacements in decisions.md preserve substance, outcome, date and author. M0-plan, ADR §2.1, threat model, PLAN and prtool.example.json agree on the file names, the keys, the fail-closed cases, exit code 2 and the Cli-owned loader, and this is consistent with ADR §4 (Cli is the composition root). No control is weakened: removing the in-code default is strictly tighter.

Required changes:
H1 [Bilbo] `llm-gateway.example.com` is both the template placeholder, which the loader must reject (M0-plan WI-05, ADR §2.1), and the synthetic "valid" host that tests must use (WI-05 (e), ADR §2.1 last bullet). A positive-path test through the loader would therefore fail closed. Use distinct values, as is already done for repositories (`your-org/your-repo` versus `example-org/example-repo`).
H2 [Bilbo] WI-08 now needs the WI-05 loader (`llm.allowedHosts`, "loader from WI-05"). Its Depends on still lists only WI-01 and WI-R1. The Lane C note says "WI-08 needs only the WI-R1 types" and the §2 graph is also stale. Add the dependency, or say explicitly that WI-08 receives options and that `llm ping` acceptance waits for WI-05.
H3 [Bilbo] Some fail-closed rules have no acceptance test. Nothing tests an invalid hostname entry or the template placeholder in `llm.allowedHosts`: WI-05 (e) lists only `allowedRepositories` cases, and WI-08 (a) covers only missing or empty. Nothing tests the per-command key scoping ("fetch needs only allowedRepositories; llm ping needs only llm.allowedHosts"). The exit code 2 is not asserted for the LLM-key cases.
H4 [Bilbo] "prtool.local.json at the repository root" does not say how the root is found at runtime: the working directory, git toplevel, a walk upward, or the tool's own checkout. The tool is meant for any user against any repository, and WI-05 (e) tests "in a temporary directory", so the lookup and its test seam must be defined. The choice also affects trust: if prtool reads the config from a repository it was run inside, a checked-in file could widen the allowlists. Faramir should confirm the chosen rule.
H5 [Bilbo] Threat model T-AG-1 and the §5 O-2 note now say that Claude Code and Copilot "route through the approved LLM gateway (the host in `llm.allowedHosts`)". That misstates the recorded resolution: coding-agent routing is not governed by prtool's config file, and a user may list any host there. Say "the organisation's approved LLM gateway" instead (details in docs/private).
H6 [Scribe] The provenance note on "Agents may commit on their own work-item branches ..." is inconsistent with the rest of decisions.md, in three ways:
- The heading and What still present the unconfirmed clause as a user directive.
- The note sits in the middle of Why rather than as a dated Amended or Provenance line.
- It says "pushing is not authorised" is unconfirmed by the user as of 2026-12-10, but the same day's "Public-repo hygiene" rule 5 records "Pushing still requires an explicit user instruction" as part of a user decision.
Reconcile the three, and say which wording is the user's.
H7 [Scribe] The "Public-repo hygiene" entry has "By: user (<personal identifier>)". That is a personal internal identifier, which rule 1 forbids in tracked content. Use "user".

Advisories (asked for by neither the decision nor the brief):
- A1 [Bilbo] The PLAN §3 "LLM access" row still says "from env / the user's existing Claude Code & Copilot CLI config". That conflicts with "prtool reads only its own process environment".
- A2 [Bilbo] "Model: prtool configuration if set" (WI-08, ADR Q4) has no key, now that the config file has a closed key set.
- A3 [Bilbo] docs/private/benchmark.md §6 still says Directory.Build.props cites the internal RFC, but Gimli has fixed it.
- A4 The M0-plan §1 line "Agents still do not commit without the user's go-ahead" predates the commit-on-WI-branches decision.
- A5 The .claude/settings.json git allow-rules in the tree are outside WI-00 and were not reviewed here.

Lockout: Bilbo and Scribe are locked out of the revision of their items. The coordinator picks the successors.

**Superseded (2026-12-10):** this REJECT is superseded by Elrond's re-review APPROVE below. H1-H7 are cleared. See "WI-16 re-review of WI-00 public hygiene (Gandalf revision ...): APPROVE ..." (Elrond).

### 2026-12-10: prtool.local.json location rule: --config, else the prtool solution root (walk up from AppContext.BaseDirectory to PrTooling.slnx), else fail closed; never cwd, git rev-parse or env var. Closed key set; model comes from the environment only

#### 2026-12-10T09-39-11: prtool.local.json location rule: --config, else the prtool solution root (walk up from AppContext.BaseDirectory to PrTooling.slnx), else fail closed; never cwd, git rev-parse or env var. Closed key set; model comes from the environment only.
**By:** gandalf
**What:** prtool.local.json location rule: --config, else the prtool solution root (walk up from AppContext.BaseDirectory to PrTooling.slnx), else fail closed; never cwd, git rev-parse or env var. Closed key set; model comes from the environment only.
**References:** faramir, elrond, gimli, galadriel, samwise, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1, docs/M0-plan.md WI-05 WI-08 WI-09, docs/security/threat-model.md T-CR-8
**Why:** Clears Faramir F2 / Elrond H4 (WI-00). The config file is the only trust anchor for the repo and LLM host allowlists, so its location must not depend on where prtool runs.

Rule, in order: (1) `--config <path>` (explicit user intent; relative to cwd); (2) `prtool.local.json` in the prtool solution root = nearest directory at or above `AppContext.BaseDirectory` containing `PrTooling.slnx`; (3) otherwise fail closed (exit 2) asking for `--config`. Never the current directory, never `git rev-parse`, never an environment variable.

File checks before parsing: refuse a resolved path containing a `fixtures` or `.prtool` directory; refuse a symlink; refuse group/other-writable files on Unix (skipped on Windows, recorded residual). Every egress command prints the config path, SHA-256 and effective values to stderr; WI-09 egress audit records the SHA-256.

Closed key set: `allowedRepositories`, `llm.allowedHosts`; unknown keys are errors. The model is NOT a config key (dropped "prtool configuration if set"); it comes from ANTHROPIC_MODEL / ANTHROPIC_DEFAULT_*_MODEL. Reason: keep the tamper-target file limited to controls.

Test seam: the loader takes the start directory and the optional --config value; it has no cwd input. WI-05 (e) adds planted-file, symlink, mode, fixtures/.prtool and no-solution-root tests.

Alternatives rejected: cwd or git toplevel (a benchmark checkout can plant a file); env var PRTOOL_CONFIG (the same injection route T-CR-4 closes); per-user ~/.config path (viable for a packaged tool later, but it moves the file away from the gitignored location the team already uses; revisit when prtool ships as a dotnet tool). Trade-off: a published binary needs --config every run.

Claude Code deny of Edit/Write on ./prtool.local.json is RECOMMENDED to the user, not applied (.claude/settings.json is user-owned). Residual (same-user edits) accepted in threat model T-CR-8 and §5. Faramir to confirm.

**Accepted (2026-12-10):** Faramir accepts this location rule in his WI-00 re-review SIGN-OFF below (F2 cleared). The Claude Code deny rule on prtool.local.json remains a recommendation to the user, not applied.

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

### 2026-12-10: WI-16 re-review of WI-00 public hygiene (Gandalf revision, working tree vs d787c84): APPROVE. H1-H7 cleared; Faramir's re-review of F1/F2 still gates the merge

#### 2026-12-10T09-43-40: WI-16 re-review of WI-00 public hygiene (Gandalf revision, working tree vs d787c84): APPROVE. H1-H7 cleared; Faramir's re-review of F1/F2 still gates the merge.
**By:** elrond
**What:** WI-16 re-review of WI-00 public hygiene (Gandalf revision, working tree vs d787c84): APPROVE. H1-H7 cleared; Faramir's re-review of F1/F2 still gates the merge.
**References:** gandalf, faramir, bilbo, scribe, docs/M0-plan.md WI-05 WI-08, docs/adr/ADR-0001-solution-layout-and-stack.md §2.1, docs/security/threat-model.md T-CR-8 T-AG-1 O-2, .squad/decisions.md, prtool.example.json
**Why:** Verdict: APPROVE (WI-16, WI-00 public hygiene, branch m0/wi-00-public-hygiene, uncommitted tree vs d787c84).

Verified:
- The inbox holds my earlier REJECT, Faramir's BLOCK and Gandalf's location-rule decision. Nothing else is pending.
- `dotnet test --solution PrTooling.slnx -c Release`: 160 total, 145 passed, 15 skipped, 0 failed.
- Leak sweep of tracked and untracked files outside docs/private/: no organisation name, benchmark repository, gateway host, internal RFC, benchmark PR number or personal handle. The only remaining hit is the generic "Cursor Bugbot" mention, which Faramir accepted as advisory A2.
- docs/private/ and prtool.local.json are git-ignored.

Items:
H1 cleared. The placeholders are `your-org/your-repo` and `llm-gateway.example.com`. The synthetic test values are `example-org/example-repo` and `gateway.example.net`. ADR §2.1 and WI-05 (e) use them consistently and say explicitly that the two sets differ.
H2 cleared. WI-08 Depends on now lists the WI-05 loader as an acceptance dependency. The Lane C note and the §2 graph are updated to match.
H3 cleared. WI-05 (e) now tests `llm.allowedHosts` when it is missing, empty, an invalid hostname or the placeholder, each with exit code 2 and naming the key. It also tests per-command key scoping in both directions, a positive path with the stderr visibility line, a planted file, no solution root, and refusal of fixtures/.prtool paths, symlinks and 0666/0620 files. WI-08 (a2) repeats the scoping test through `llm ping`.
H4 cleared. The location rule is `--config`, otherwise a walk up from AppContext.BaseDirectory to the directory holding PrTooling.slnx, otherwise exit 2. It never uses the current directory, git rev-parse or an environment variable. ADR §2.1, WI-05, T-CR-8, the per-PR checklist, PLAN §3 and the inbox decision state it identically. The test seam is the start directory plus an optional `--config`, with no current-directory input, so the rule is testable. The planted-file test also runs with the current directory set to the fake checkout.
H5 cleared. T-AG-1 and O-2 now refer to "the organisation's approved LLM gateway (details in docs/private/)" and state that `llm.allowedHosts` governs only prtool's own calls.
H6 cleared. The diff against the pre-edit backup shows only provenance and attribution changes:
- The heading and What now limit the user directive to the commit clause.
- A dated Provenance line replaces the note that sat in the middle of Why.
- Hygiene rule 5's push clause is annotated as a coordinator working rule.
- M0-plan §1 matches.
H7 cleared. The By line is now "user, recorded by coordinator". The earlier advisories are also addressed: PLAN §3 LLM row (A1), no model key (A2), benchmark.md §6 (A3) and M0-plan §1 (A4).

Advisories (asked for by neither the requirements nor the recorded decisions):
- A1 A relative `--config` path resolves against the current directory, but the loader has no current-directory input. State that the Cli makes the `--config` path absolute before calling the loader, so that the seam stays pure.
- A2 The quoted user wording "yes, commit on the work-item branches" is attested by the coordinator. No tracked log records it, so record the source in orchestration-log.
- A3 This is pre-existing. The PLAN §3 GitHub row ("reuse `gh auth token`") conflicts with WI-05/T-CR-1 ("our process never reads or holds the gh token").
- A4 Faramir must still re-review F1/F2 (lockout wi-00, reviewer faramir). T-CR-8 records the deny rules on prtool.local.json as recommended to the user, not applied, and accepts the residual risk. Faramir's F1 offered that alternative, but only Faramir can accept it.
- A5 Carried over: the git allow-rules in .claude/settings.json are outside WI-00 and were not reviewed. Pair them with Faramir A3 (a local leak-guard hook).

Supersedes Elrond's WI-00 REJECT above.

Lockouts wi-00 and wi-00-squad cleared 2026-12-10 (Faramir sign-off, Elrond approve); successor Gandalf.

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction
