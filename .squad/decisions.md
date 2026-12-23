# Squad Decisions

## Active Decisions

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

### 2026-12-10: WI-16 re-review of plan and schema follow-ups (Samwise, 25eae07 on m0/plan-schema-followups): APPROVE, no required changes. PS-R1 cleared; 1 new advisory (README cross-engine sentence overclaims for a trailing LF)

#### 2026-12-10T20-31-01: WI-16 re-review of plan and schema follow-ups (Samwise, 25eae07 on m0/plan-schema-followups): APPROVE, no required changes. PS-R1 cleared; 1 new advisory (README cross-engine sentence overclaims for a trailing LF).
**By:** elrond
**What:** WI-16 re-review of plan and schema follow-ups (Samwise, 25eae07 on m0/plan-schema-followups): APPROVE, no required changes. PS-R1 cleared; 1 new advisory (README cross-engine sentence overclaims for a trailing LF).
**References:** samwise, gandalf, galadriel, gimli, faramir, 427c5842, docs/schema/prstory.v1.schema.json $defs/path, docs/schema/README.md §2, docs/M0-plan.md WI-06 (g) WI-07s WI-R2
**Why:** Scope: git diff fba4ff3 25eae07 --stat shows 3 files, +5/-3 (docs/M0-plan.md, docs/schema/README.md, docs/schema/prstory.v1.schema.json). Nothing outside the PS-R1 fix and advisories A1 to A3. Author is a noreply address.

PS-R1 is cleared. The $defs/path pattern is now ^(?!/)(?![\s\S]*//)(?![\s\S]*/$)(?!([\s\S]*/)?\.{1,2}(/|$))[^\\\u0000-\u001f\u007f]+$, which is exactly the fix I required. I checked it with my own ECMA harness, reading the pattern from the worktree's schema file. With RegExp in non-u and u mode, and with ajv 8 draft 2020-12 under unicodeRegExp true and false (both bare $defs/path and embedded in the example document), 11 accept and 22 reject vectors all behave as expected, 0 failures. The reject vectors include a<U+2028>/, a<U+2028>//b, a<U+2028>/.., a<U+2029>/./b, <U+2028>/., x<U+2028>y/../z, and a<U+2028><U+2029>//. Both examples validate in both ajv modes. As a mutation check, reverting each lookahead alone to '.*' makes ECMA accept that lookahead's U+2028 vectors, so each change is necessary. Python re gives the same results on these vectors. No tracked file outside fixtures/raw contains U+2028 or U+2029, raw or as a \u escape, so no corpus outcome changes.

A1 to A3 match the code names:
- A1: PrTooling.Redaction.DiffSide is in src/PrTooling.Redaction/DiffSide.cs on m0/wi-r1-redaction. Core's Side is in src/PrTooling.Core/Model/Enums.cs on m0/wi-03-core-types. The new line agrees with WI-04 (iii).
- A2: WI-06 (g) now requires bodyEditedAfterReview to be null, and requires snapshot-manifest.v1.schema.json to permit null. That schema is a WI-06 deliverable (M0-plan line 231), so the criterion lands in the right place.
- A3: KnownPublicValues.DefaultSha256 (Allowlists.cs:81, currently FrozenSet.Empty), KnownPublicValueHashes.Sha256 (m0/wi-14-security, 4 entries) and EngineTests.Built_in_known_public_set_is_empty_until_wi14_delivers_it (EngineTests.cs:306) all exist under those exact names. "Exactly the four WI-14 hashes" matches the entry count.

Integration: I merged main and all eight m0 branches in a scratch --no-local clone, with m0/plan-schema-followups at 25eae07. There were no conflicts. restore --locked-mode passed, and build -c Release -warnaserror gave 0 warnings and 0 errors. Tests: 1485 total, 1468 passed, 17 skipped, 0 failed. These counts are the same as at fba4ff3.

ADVISORY (new; does not block)
A1: The new README §2 sentence says the lookaheads "give the same result in ECMA, .NET and Python engines". That holds for the lookaheads, but not for the whole pattern. In .NET Regex and Python re, the final '$' also matches before a trailing LF. So both engines accept "a\n" and "a/b\n", while ECMA rejects them. I probed this in .NET 10 and Python 3. The schema is right, because ECMA is the normative dialect, and the hand-coded RepoPath rejects control characters, so nothing is affected today. Suggested fix: say "its lookaheads behave the same in ECMA, .NET and Python". Also add that a non-ECMA consumer of the pattern must anchor the end with \z, or rely on RepoPath. Gandalf or Bilbo can make this in-place 1.0 wording fix whenever convenient.

Earlier advisories A4 (stale rule-5 justification on wi-14) and A5 (branch placement) still stand as recorded in 427c5842.

### 2026-12-11: Review progress and selections are tracked at whole-line granularity only; no character/column ranges

#### 2026-12-11T08-19-56: Review progress and selections are tracked at whole-line granularity only; no character/column ranges
**By:** user (via coordinator)
**What:** Review progress and selections are tracked at whole-line granularity only; no character/column ranges
**References:** gandalf, legolas, samwise, docs/schema/README.md, docs/schema/reviewstate.v1.schema.json
**Why:** User directive (2026-12-11): "we don't need to keep track of reviewed characters/selection ranges, just lines."

Status: the v1 contracts already comply. ReviewState.reviewedRanges are line intervals (startLine/endLine per path+side); PrStory change.selection is a list of line ranges within a hunk; README §2 says anchors are line-based only; column anchors are listed as out of scope in M0-plan. No PR (#1–#8) needs changing.

Going forward: no character offsets or column ranges in any schema, store, API or UI. M1 viewer "range marking" (React and Blazor) marks and persists whole lines only; a partial-line selection in the UI rounds out to the full lines it touches. Column anchors are not a future-version candidate unless the user reverses this.

