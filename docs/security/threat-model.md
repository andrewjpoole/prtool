# Threat model: evolved-pr-tooling (M0, with forward notes for Exp 6)

Status: draft v1, revised 2026-12-09 to reconcile with ADR-0001, `docs/schema/README.md` and `docs/M0-plan.md`; revised again 2026-12-09 by Bilbo (assigned successor) to clear Elrond's review and record the user's approvals (O-1 to O-4), the deny-read rules, the read-only git fallback and the Claude Code LLM configuration; revised again 2026-12-09 by Gimli (assigned successor) to clear Elrond's re-review (RR1, RR3, RR4, RR5; advisory A4); revised 2026-12-10 by Bilbo for the public repository (WI-00): benchmark specifics moved to the untracked `docs/private/benchmark.md`, allowlists sourced from the local `prtool.local.json`, no control changed; revised 2026-12-10 by Gandalf (assigned successor) to clear Faramir's WI-00 BLOCK and Elrond's WI-00 REJECT: new T-CR-8 (configuration file tampering and planting), T-AG-1 and O-2 wording. Owner: Faramir (Security). Reviewers: Gandalf (architecture), Elrond (review gate).
Scope: milestone M0 in `docs/PLAN.md` §10 (scaffold, CI, `PrStory` schema and validator, `prtool fetch`, snapshots of the benchmark core, gh and LLM auth startup checks, LLM client with debug capture and cache). Exp 1 to Exp 6 are covered only where M0 design choices constrain them, and are marked **[forward]**.
Companion: `docs/security/redaction-spec.md` (detectors, placeholder format, enforcement points, tests).

> This document is an engineering threat model. It is not regulatory guidance and does not interpret FCA rules. Compliance interpretation belongs to your organisation's Compliance / Legal function.

## 1. Purpose, legitimate business reason and data minimisation

**Legitimate business reason.** The engineering team running this experiment is evaluating whether review-time tooling (story grouping, change classification, range tracking, tours, call-graph navigation, narrated debugging) improves the quality and speed of code review. Evaluating that requires realistic, already-merged PRs from an internal repository (the benchmark repository, named only in the local, untracked `docs/private/benchmark.md`) as a fixed benchmark. Holding local copies of those PRs is necessary for deterministic, repeatable experiments and to avoid repeated live API calls.

**Data minimisation commitments.**

1. Only the PRs listed in the local, untracked `docs/private/benchmark.md` (chosen per `docs/PLAN.md` §6) are snapshotted (benchmark core first; reserves only when a scale test is started). No bulk or whole-repo export.
2. Only files touched by the PR are captured at base and head (`files/base|head/**`), not the full tree. Exception, M0: when `gh pr diff` truncates a diff, fetch creates an empty bare repository under `.prtool/git/<owner>/<repo>/` and runs `git fetch --depth=1 --filter=blob:none <allowlisted url> <mergeBaseSha> <headSha>` to compute the diff locally (T-CR-7; M0-plan WI-07). Nothing is cloned and no other history is fetched. The repository then holds exactly two commit objects (merge base and head), their trees (which list every path in the repository at those two commits) and only the blobs the diff needed. **The two commit objects carry their author and committer names and emails, and their messages.** They are an accepted, bounded exception to item 3: they stay in `.prtool/git/` (gitignored, 0700 directories, 0600 files), are never copied into the snapshot (emails are still dropped from `commits.json`), and are deleted by `prtool purge` under item 7 (T-PII-2). Exception, **[forward]** Exp 5/6: a head checkout is needed for Roslyn and test runs; it is a transient local clone under `.prtool/checkouts/`, deleted after the spike.
3. Commit author and committer **email addresses are dropped** at fetch time from everything written to the snapshot; only GitHub logins are retained. The only exception is the two git-fallback commit objects in item 2, which stay in `.prtool/git/` and are purged (T-PII-2). Reviewer logins in evaluation-only data are kept locally and pseudonymised (`reviewer-1`, `reviewer-2`) in anything shared or committed.
4. Binary and key-material files (`.pfx`, `.p12`, `.snk`, `.jks`, `.keystore`, `.key`, `.pem` containing a private key) are never stored; the manifest records them as excluded with a reason. Their diff hunks are kept only as line-preserving placeholders (redaction-spec §3.8).
5. Snapshots live only in `fixtures/raw/` (gitignored, never committed, never synced). Nothing derived from a real snapshot is committed without an explicit, recorded user decision. CI and committed tests use **synthetic fixtures** (`fixtures/synthetic/`).
6. Linked work item text (ADO/Jira) is **not** fetched in M0. It is not source code, is outside the confirmed LiteLLM approval, and is the most likely place for customer names.
7. Retention: raw snapshots, debug captures, cache and traces are deleted at the end of the experiment phase (`docs/PLAN.md` §12), or 90 days after the last experiment write-up, whichever is earlier. `prtool purge` (M0-plan WI-06) deletes `fixtures/raw/` and `.prtool/`, including `.prtool/git/` and `.prtool/redaction.key`.

**FCA note.** Outputs of this tool (`PrStory`, classifications, tours, narrated traces, review-progress state) are **review aids**. They must not be used as the sole, or primary, control evidence for approving regulated change. Retro-authored output in particular is model-generated, can be wrong, and is susceptible to prompt injection (T-PI-*). Existing change-approval controls remain authoritative. This is not regulatory guidance.

## 2. Assets

| ID | Asset | Sensitivity | Why it matters |
|---|---|---|---|
| A1 | `gh` auth token (from `gh auth token`) | Secret | Typically `repo` scope over every repo the user can access, including write. Compromise is far beyond this project. |
| A2 | LLM gateway credentials: the header values in `ANTHROPIC_CUSTOM_HEADERS`, and the base URL in `ANTHROPIC_BASE_URL` (shared with the user's Claude Code configuration) | Secret | Spend, and access to an approved egress channel for source code. Because they are the user's Claude Code credentials, a leak also exposes the user's coding-agent access. |
| A3 | Raw PR snapshots (`fixtures/raw/`) | Confidential (private source, customer-adjacent identifiers, employee personal data) | Private IP; may contain client ids, tenant names, test data, accidentally committed secrets. |
| A4 | Secrets that happen to be inside PR diffs | Secret (third-party) | If a real secret is in a merged PR, it is already a leak that needs rotation; the tool must not spread it further. |
| A5 | Evaluation-only data (reviews, inline comments, post-review fixup commits) | Confidential + **integrity-critical** | Leaking it to the retro-author silently invalidates every experiment result. |
| A6 | Prompts, LLM responses, response cache, debug captures (`.prtool/`) | Confidential | Contains (redacted) source and model output derived from it. |
| A7 | `PrStory` and `ReviewState` documents | Confidential (derived) + integrity | Drive what the reviewer looks at; a manipulated story can hide a significant change. |
| A8 | **[forward]** Debugger traces (Exp 6) | Confidential, potentially secret | Runtime variables can hold tokens, connection strings, keys, test PII. |
| A9 | Developer workstation and ambient cloud credentials (`az` CLI login, `DefaultAzureCredential` chain, Key Vault access) | Secret | Running tests or MSBuild from the benchmark repo executes code that can reach these. |
| A10 | Build and dependency supply chain (SDK, NuGet, npm/pnpm, netcoredbg, GitHub Actions) | Integrity | Compromise means code execution on the workstation with A1, A2, A9 in reach. |

## 3. Trust boundaries and data flows

```
 [GitHub (private repo)] --TB1--> gh CLI (subprocess, user's token) --> prtool fetch
          |                                                              ^
          +--TB1--> read-only git (--depth=1 fetch of 2 commits, never -+   fallback when gh truncates a diff;
                    push) into .prtool/git/<owner>/<repo>/ (TB2)             manifest records the method
                                                                         |
                                     secret/PII scan (findings, no values) + exclusions
                                                                         v
                          fixtures/raw/<owner>/<repo>/<n>/{author-visible,eval-only}/   (TB2: local disk, gitignored)
                                                                         |
                    author-visible loader only (type-level split)        |   eval-only loader (scoring only)
                                                                         v
                         prompt builder --> REDACTOR (fail closed) --> RedactedText
                                                                         |
                                   TB3: network egress (HTTPS; ANTHROPIC_CUSTOM_HEADERS on this request only)
                                                                         v
                         [approved LLM gateway, host from prtool.local.json] --> [model provider]  (outside our control)
                                                                         |
                          response --> REDACTOR (response scan) --> cache / debug capture (.prtool/, TB2)
                                                                         |
                                      schema + coverage + link validators (untrusted output)
                                                                         v
                                                        PrStory (.prtool/stories/<owner>/<repo>/<n>/, TB2)
                                                                         |
                           TB4: loopback HTTP --> PrTooling.Web.Api (127.0.0.1) --> React viewer / Blazor viewer (browser)

 [forward] Exp 6: head checkout --> dotnet test under netcoredbg (DAP) --> step events + locals
           --> TRACE REDACTOR (names, types, values; depth/size caps) --> Trace on disk (TB2) --> LLM narration (TB3)
           TB5: test process <-> emulators only (Azurite, Service Bus/Cosmos emulators, app-specific emulators); no real Azure

 Side channel (TB6): coding agents (Claude Code, Copilot CLI, Squad agents) reading files in this repo send what they read to their
                     model provider, through the same approved LLM gateway (O-2 resolved).
```

Trust boundaries:

- **TB1** GitHub to workstation. Authenticated by the user's gh token (and, for the git fallback, the user's existing git credential setup). Data entering is untrusted content (attacker-influenceable via PR text, though the repo is internal).
- **TB2** Local disk. Protected by OS account and FileVault. Not a confidentiality boundary against other processes running as the same user.
- **TB3** Workstation to the user's approved LLM gateway (for example a LiteLLM proxy; its host is listed in `llm.allowedHosts` in the gitignored `prtool.local.json`). The only approved egress for LLM calls. Approval covers source code, and also PR titles, PR bodies and commit messages from the same repository (O-1), reviewer comments for the LLM judge (O-4), and Exp 6 trace values from local emulator runs (O-3), each with the conditions in T-EG-2 and §5.
- **TB4** Loopback HTTP between the API and browser viewers. Any web page open in the same browser, and any local process, can reach loopback.
- **TB5** **[forward]** Test process to emulators. Must never cross to real environments.
- **TB6** Coding agents operating on the working tree. Their model traffic routes through the approved gateway (O-2), but it bypasses prtool's redactor, so what they read is what is sent. This is easy to forget.

## 4. Threats (STRIDE)

Likelihood (L) and Impact (I): H / M / L. Owner is the agent expected to implement the mitigation. "M0" means it must land before the M0 gate.

### 4.1 Credential handling (A1, A2)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-CR-1 | I | gh token or LLM gateway credential headers (`ANTHROPIC_CUSTOM_HEADERS` values) written to logs, OTel spans, exception messages, debug captures, console output, the cache, the egress audit or `.squad/`. | M | H | Our process never reads the gh token (gh uses its own store). Gateway header values held only in memory and attached only to the outbound request to the allowlisted host. Never log or format them: no `ToString()` overrides that include them, no structured-log properties. Startup check reports "present" or "missing", never the value, prefix, suffix or length. `HttpClient` header logging stays redacted (the .NET default); do not enable header-value logging. OTel: no request/response bodies, no headers; URLs must carry no credentials. Canary test (redaction-spec §8 test 39) asserts a planted gh token appears nowhere and planted gateway headers appear only on the outbound LLM request. | Gimli, Galadriel | M0 |
| T-CR-2 | I | Token visible in process list or shell history because it is passed as a command-line argument or embedded in a git remote URL. | M | H | Never pass tokens on argv or in URLs. `prtool` calls `gh` and lets `gh` use its own credential store; the git fallback relies on the user's existing git credential setup (T-CR-7). If a child process needs a credential, it gets it from its own store, never from prtool. | Gimli | M0 |
| T-CR-3 | E | gh token has broad `repo` (write) scope; a bug or injected instruction causes a write (comment, label, merge, push). | L | H | The gh wrapper is **read-only by construction**: allowlist of subcommands (`gh auth status`, `gh pr view`, `gh pr diff`, `gh api` with GET only). Reject `-X`/`--method` other than GET, `-f`/`-F` body fields, and `graphql` mutations. Repository allowlist from `allowedRepositories` in the gitignored `prtool.local.json` (M0: the benchmark repository only). No default in code; a missing file or empty list fails closed before any gh or git call (M0-plan WI-05). Exp 4 "export to GitHub" is a separate, explicitly confirmed path, out of M0. | Gimli | M0 |
| T-CR-4 | S / I | LLM base URL redirected (misconfig, env var poisoning of `ANTHROPIC_BASE_URL`, HTTP redirect) to a non-approved host, sending source code and the credential headers elsewhere. | L | H | Base URL must be HTTPS (plain HTTP only for `127.0.0.1`/`localhost`) and its host must match the allowlist, `llm.allowedHosts` in the gitignored `prtool.local.json` (ADR-0001 §2.1). There is no default in code: a missing file or empty list fails closed before any request, and no environment variable can extend it. Redirects to any other host are refused, so the headers are never sent there. Never disable TLS validation. Refuse direct provider endpoints (api.openai.com, api.anthropic.com and so on) unless explicitly allowlisted by the user. | Galadriel | M0 |
| T-CR-5 | I | Reusing "the user's existing Claude Code configuration" pulls in other secrets or copies the gateway credentials into project state. | M | M | User decision C: prtool reads `ANTHROPIC_BASE_URL`, `ANTHROPIC_CUSTOM_HEADERS` and `ANTHROPIC_MODEL` / `ANTHROPIC_DEFAULT_*_MODEL` from its own process environment only. It never parses Claude Code's, Copilot's or any other tool's settings files (decision "prtool reads only its own process environment", Gimli 2026-12-09; changing that needs a new decision). The user supplies the values by running prtool from a Claude Code session, which passes them on; `ANTHROPIC_CUSTOM_HEADERS` is never put in a plaintext dotfile. Header values are never logged, cached, captured or written to disk or to `.squad/`. `.env.example` documents the variable **names** only, with no values (M0-plan WI-08). There is no `.env` workflow: prtool never loads `.env`, and agents and tests never read `.env` files. | Galadriel | M0 |
| T-CR-6 | D | Auth failure surfaces as a stack trace that includes request details. | M | L | Startup checks catch auth errors and print a single actionable line (`gh auth login`, or set `ANTHROPIC_BASE_URL` / `ANTHROPIC_CUSTOM_HEADERS`). No stack traces for auth problems (`docs/PLAN.md` §4.3). | Gimli, Galadriel | M0 |
| T-CR-7 | E / I | The git fallback for truncated diffs (user decision E) writes to the remote (push), rewrites remotes or credentials, runs repository-supplied code (hooks, external diff drivers, textconv), or fetches from a non-allowlisted source. | L | H | Git access is **read-only** and limited to two commits: `init --bare` of an empty repository under `.prtool/git/<owner>/<repo>/`, then one `git fetch --depth=1 --filter=blob:none https://github.com/<allowlisted owner/repo>.git <mergeBaseSha> <headSha>` (merge base from the gh compare call), plus local read commands (`rev-parse`, `diff`, `cat-file`, `show`) on that repository. Reject `clone`, `push`, `remote add`/`set-url` and `config` writes from input, `submodule`, a fetch without `--depth=1` or with any other refspec, and URLs that embed credentials or are not allowlisted. Argument list, no shell; `GIT_TERMINAL_PROMPT=0`; `-c core.hooksPath=<empty dir>` on every invocation and an empty template directory (no hooks); diffs computed with `--no-ext-diff --no-textconv`. A fake-runner test asserts the fetch arguments contain `--depth=1` and exactly the two SHAs (M0-plan WI-07 (d)). The two commit objects carry emails; see §1.1 item 2 and T-PII-2. Uses the user's existing git credentials; prtool never reads or passes a token. The manifest records that git produced the diff (M0-plan WI-06, WI-07). | Gimli | M0 |
| T-CR-8 | T | `prtool.local.json` is the only source of both allowlists, and it is a local, unreviewed file. (a) A file planted in a repository that prtool runs inside (a benchmark checkout, the git fallback store under `.prtool/`, a later Exp 5/6 head checkout) is picked up and widens the allowlists. (b) A process running as the user, including a coding agent steered by injected PR content, edits the file to add a host or repository, redirecting egress. | M | H | **Fixed location rule** (ADR-0001 §2.1): `--config <path>`, otherwise `prtool.local.json` in the prtool solution root found by walking up from `AppContext.BaseDirectory` to `PrTooling.slnx`, otherwise fail closed. Never the current directory, never `git rev-parse`, never an environment variable. This closes (a). **File checks:** refuse a resolved path containing a `fixtures` or `.prtool` directory, a symbolic link, or (Unix) a group- or other-writable file; exit code 2. **Tamper visibility:** every command that uses an allowlist prints the config path, its SHA-256 and the effective values to stderr before its first gh, git or LLM call; the egress audit records the SHA-256 per LLM call (M0-plan WI-09). **Recommended to the user, not applied by the team** (`.claude/settings.json` is user-owned): add `Edit(./prtool.local.json)` and `Write(./prtool.local.json)` to the Claude Code deny list. **Residual, accepted:** none of this stops (b) by a same-user process. Such a process can already use the user's gh and git credentials and the gateway headers in its environment, so the file is not the weakest point; the controls above make the change visible, the deny rules (if applied) do not cover shell writes, and on Windows the mode check is skipped. Tests: M0-plan WI-05 (e) (planted file, symlink, mode, `fixtures`/`.prtool` paths, no solution root). | Gimli | M0 |

### 4.2 Secrets inside PR diffs (A4)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-SD-1 | I | A secret in a PR diff or touched file (added, removed, or context) is sent to the LLM. | M | H | Redactor runs on **every** prompt before egress and fails closed (redaction-spec §5). The LLM client accepts only a `RedactedText` type that the redactor alone can construct: it lives in the separate pure assembly `PrTooling.Redaction` (ADR-0001), sealed non-record class, internal constructor, `InternalsVisibleTo` only its test project, not deserialisable (redaction-spec §4, test 40). | Galadriel, Gimli | M0 |
| T-SD-2 | I | A secret in a merged PR goes unnoticed (nobody rotates it). | M | H | `prtool fetch` scans the diff and touched files, prints a `SECURITY:` line per finding immediately, writes `security-findings.json` (no values) and exits with a distinct code (redaction-spec §6). The user reports it through the organisation's normal security incident route; the tool does not rotate anything. Removed (`-`) lines count: the secret is still in git history. | Gimli | M0 |
| T-SD-3 | I | The finding record itself leaks the secret (value, prefix/suffix, unsalted hash). | M | H | Findings carry category, location, detector and an HMAC-derived placeholder id only. No partial values. | Gimli | M0 |
| T-SD-4 | I | Key material committed as a binary file (for example a `.pfx` test certificate added by a client-certificate authentication PR) is stored or sent. | M | H | File-type denylist at fetch: never store, never send; recorded as excluded. Excluded text files keep only line-preserving `EXCLUDED_FILE` placeholders in `diff.patch`, including the hunk-header function context, which git can fill with a key line (redaction-spec §3.8). Long base64 blobs next to cert/key identifiers are redacted (redaction-spec §3.2 `CERTIFICATE_BLOB`). | Gimli | M0 |
| T-SD-6 | I | A hash of line content in a derived, shareable artefact (`PrStory` HunkRef or diff hash) lets someone who sees the redacted hunk brute-force a low-entropy secret on the redacted line. | M | H | HunkRefs and diff binding are content-blind: `h1-`/`f1-` over paths and hunk-header numbers, `dfp1-` over file entries, hunk positions and prefix characters only (`docs/schema/README.md` §4). Content binding via `prRef` SHAs. Raw `diffSha256` and file hashes stay local in the manifest. Callers that validate a story against a snapshot must also check that `prRef` equals the manifest's `prRef`, since the fingerprint alone does not bind content. | Gandalf, Gimli | M0 |
| T-SD-5 | D | Crafted PR content causes catastrophic regex backtracking in the detector (ReDoS), stalling fetch or authoring. | L | M | Detectors use `RegexOptions.NonBacktracking` where supported, otherwise a match timeout. On timeout or on lines longer than the cap, fail closed (redact the whole line). Redaction engine and §3.9 limits: M0-plan WI-R1. | Galadriel | M0 |

### 4.3 PII minimisation in fixtures (A3)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-PII-1 | I | Raw snapshots are committed or pushed (this repo may be shared more widely than the source repo). | M | H | `.gitignore` default-denies `fixtures/*` except `fixtures/synthetic/`; `fixtures/raw/` is listed explicitly. Elrond's gate rejects any PR adding files under `fixtures/` other than synthetic ones. CI check (M0-plan WI-01): the build fails if any tracked file under `fixtures/` is outside `fixtures/synthetic/` and is not `fixtures/README.md`. gitleaks (WI-01) covers detector hits in committed content. A pre-commit hook for the same path check is deferred (M0-plan §8). | Elrond, Gimli | M0 (WI-01) |
| T-PII-2 | I | Employee personal data (commit emails, names, reviewer identities) held without need. | H | L | Drop emails at fetch from everything written to the snapshot. Keep logins locally; pseudonymise reviewers in anything shared. Bounded exception: when the git fallback runs, the two fetched commit objects (merge base and head) in `.prtool/git/<owner>/<repo>/` carry author and committer emails. They stay there (0700), are never copied into the snapshot, and are deleted by `prtool purge` (§1.1 items 2 and 7; M0-plan WI-07). | Gimli | M0 |
| T-PII-3 | I | Customer-adjacent identifiers (client ids, tenant ids, tenant names, webhook URLs pointing at real customers, test data with real-looking emails or phone numbers) reach the LLM or shared write-ups. | M | M | Redactor PII and identifier categories (emails, UK phone numbers, sort codes and account numbers, IBANs, card PANs, keyword-context GUIDs, non-test webhook hostnames as a flag). Write-ups (Bilbo) quote only synthetic or redacted snippets. | Galadriel, Bilbo | M0 |
| T-PII-4 | I | Snapshots copied off the machine by backup or sync (iCloud Desktop/Documents, Time Machine to shared media, Dropbox). | L | M | Keep the repo outside synced folders (`~/dev` is fine). `.prtool/` and `fixtures/raw/` created with owner-only permissions (0700 dirs, 0600 files). The redaction key `.prtool/redaction.key` is created by the file-backed `IRedactionKeyProvider` in `PrTooling.Cli` (M0-plan WI-07s-a, after the canonical `.prtool` check): 32 random bytes, mode 0600 at creation inside a 0700 `.prtool/`, reused on later runs, fail closed if unreadable, value never output. FileVault assumed on. Residual (macOS ACLs): an access control list inherited from a parent directory can grant other users access beyond the 0700/0600 mode bits; `UnixFileMode` and the mode tests do not see ACLs (§5). | Gimli (perms, key provider), user | M0 |

### 4.4 LLM egress scope (A2, A3, A6)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-EG-1 | I | More is sent than needed (whole files, unrelated files, eval-only data, very large PRs). | M | M | Per-run token and cost cap that aborts the run; the egress audit records the partitions used (M0-plan WI-09). Author-visible prompt builder that sends only author-visible inputs, after redaction, and chunks oversize PRs hierarchically (Exp 1) rather than sending them whole; per-request token cap (M0-plan §7 forward notes). | Galadriel | M0: per-run cap (WI-09). M1: prompt builder, per-request cap |
| T-EG-2 | I | Non-source data sent under a "source code" approval: linked work item text, review comments (LLM judge), runtime traces (Exp 6). | M | M | All approved by the user on 2026-12-09, with conditions (§5). **PR text (O-1, approved):** the diff, touched files, commit messages, PR title and body (Bugbot block stripped) are in scope. The single switch that omits PR body and commit messages stays in the code and is **on by default** (they are sent); home: M1 Authoring prompt builder (M0-plan §7). **LLM judge (O-4, approved):** the judge may interpret human reviewer comments when scoring retro-authored stories. Deterministic scoring stays the primary metric; judge scores are reported separately and labelled; the judge is its own assembly (`PrTooling.Scoring.Judge`, ADR-0001 §4) that sends only `RedactedText`. **Trace values (O-3, approved):** Exp 6 narration may send captured variable values from locally run tests against emulators, never production data, with every safeguard kept: redaction (E6), depth and size caps (T-DB-2), a scrubbed environment and the non-local endpoint check (T-DB-4). **Work item text:** still excluded (§1.6). Redaction (E2) applies to everything before it leaves the machine. | Galadriel, Gandalf | M0 / [forward] |
| T-EG-3 | R | No record of what left the machine. | M | M | Egress audit log in `.prtool/audit/egress.jsonl`: timestamp, run id, PR ref, prompt version, redaction policy version, SHA-256 of the redacted payload, redaction counts by category, model, tokens, cost. No content. | Galadriel | M0 |
| T-EG-4 | D | Runaway spend (retry storms, 3x stability reruns across 10 PRs, large PRs). | M | L | Bounded retries with backoff; per-run budget cap that aborts; cache keyed on (prompt version, redaction policy version, redacted input hash, model). | Galadriel | M0 |
| T-EG-5 | I | Cached responses or debug captures retain content longer than needed. | M | L | Both live in `.prtool/` (gitignored, 0700), covered by `prtool purge` and the retention rule in §1. Debug capture is off by default and enabled per run. | Galadriel | M0 |

### 4.5 Prompt injection from PR content into the retro-author (A7)

PR titles, bodies, commit messages, code comments, string literals and test data are attacker-influenceable (any contributor, or content pasted from outside). Treat them as untrusted data in every prompt.

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-PI-1 | T | Injected text steers the retro-author to classify a significant change as Trivial or to leave it out of the narrative, hiding it from the reviewer. | M | H | Coverage validator (every changed line in exactly one `Change`, every `Change` in a `Group` or `Ungrouped`) cannot be bypassed by model output. Deterministic classifier (Exp 2a) runs first; the LLM may not downgrade a hunk that the deterministic layer or a sensitivity rule marks significant (auth, crypto, config, infra, dependency files). Viewer always offers "show everything". FCA note in §1: review aid only. | Galadriel, Gandalf | M0 (validator), M1 (classifier) |
| T-PI-2 | T / I | Injection makes the model emit markdown that exfiltrates data when rendered (remote image URLs carrying content in the query string) or runs script in the viewer (XSS). | M | H | Treat `PrStory` text as untrusted. Markdown rendered with raw HTML disabled and sanitised output; link schemes allowlisted (`pr://`, `comment://`, `group://` per `docs/schema/README.md` §7.2, plus `https://github.com/<allowlisted repo>`); no remote images. Strict Content Security Policy on both viewers: `default-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'`. | Legolas | M1 (viewer); schema constraints M0 |
| T-PI-3 | E | **[forward]** If the retro-author is later given tools (read file, search, run tests), injection drives tool calls outside the snapshot or with side effects. | L | H | M0 retro-author has no tools: single structured completion, JSON output validated against the schema. Any future tool is read-only and confined to the author-visible snapshot view; no network, no shell, no `gh`. | Galadriel | [forward] |
| T-PI-4 | T | Delimiter breaking: PR content closes the prompt's data section and appends instructions. | M | M | Strip the Cursor Bugbot block at fetch, failing closed on an unterminated block (M0-plan WI-06). Wrap untrusted content in clearly delimited, per-request random fences; state in the system prompt that fenced content is data (M1 Authoring prompt builder, M0-plan §7 forward note). Prompt injection is not fully preventable; the controls that matter are T-PI-1 and T-PI-2, which hold even when the model is fooled. | Gimli (stripping), Galadriel (fences) | M0: Bugbot stripping (WI-06). M1: fences |

### 4.6 Evaluation-data leak to the retro-author (A5, integrity)

This is an integrity property, not a confidentiality one, but it is a **must-not**: one leak silently invalidates the experiment.

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-EV-1 | T | Reviews, inline comments or eval-only commits reach the authoring prompt through a shared loader, a "load everything" convenience method, or the cache. | M | H | Snapshot split **on disk** (`author-visible/` and `eval-only/` directories) and **in types** (`AuthorVisibleSnapshot` has no member that can reach eval-only data; `PrTooling.Authoring` does not reference the eval loader). An architecture test asserts the dependency rule. Egress audit records which snapshot partitions fed each prompt. | Gandalf, Gimli, Samwise | M0 |
| T-EV-2 | T | Leakage through content that is nominally author-visible: post-review fixup commit messages ("address review comments", "per X's feedback"), a PR body edited after review, Bugbot summaries. | H | M | Let `T` be the earliest of every review's `submittedAt` (any state, any author, bots such as Bugbot included) and every inline review comment's `createdAt`. A commit is eval-only (`eval-only/post-review-commits.json`) if its author date **or** committer date is at or after `T`, compared as UTC instants (ties are eval-only; pending reviews with a null `submittedAt` do not count, dismissed reviews do); this errs towards exclusion (rebased pre-review commits may be excluded). No reviews and no inline comments: all commits author-visible. Their diffs remain in the final diff, which is unavoidable and must be stated in write-ups (T-EV-3). Strip Bugbot blocks (fail closed on an unterminated block). Record `firstReviewAt` and `bodyEditedAfterReview` in the manifest (`docs/M0-plan.md` WI-06). Residual: commit dates are client-set and top-level PR conversation comments do not move `T`. | Gimli, Galadriel | M0 |
| T-EV-3 | T | The final merged diff already contains review-driven fixes, so "Significant recall" against review comments is optimistic. | H | M | Methodological, not preventable by code. Every write-up states it (Bilbo). Option for Gandalf: author against the diff at the commit before first review where feasible (the benchmark PRs with long review histories). | Gandalf, Bilbo | M1 |

### 4.7 Debugger variable capture **[forward, Exp 6]** (A8, A9)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-DB-1 | I | Captured locals include tokens, connection strings, keys, credential objects, request headers or test PII; they are written to disk and sent for narration. | H | H | Redact at capture, before persisting: name-based (`password`, `secret`, `key`, `token`, `sig`, `credential`, `connectionstring`, `authorization`, `cookie`), type-based denylist (`TokenCredential` and subclasses, `AccessToken`, `X509Certificate2`, `RSA`/`ECDsa`, `SecureString`, `IConfiguration`, `HttpRequestHeaders`, `NetworkCredential`), then the value detectors from the redaction spec. Trace schema records `redacted`/`truncated` flags. | Gimli | Exp 6 |
| T-DB-2 | D / I | Unbounded serialisation of object graphs (huge collections, cycles, `HttpContext`, DI containers). | H | M | Caps: depth 3, 20 items per collection, 512 chars per string, 16 KiB per step, 50 MiB per trace; cycle detection. Over-cap values are summarised, never fully captured. | Gimli | Exp 6 |
| T-DB-3 | T / E | DAP `evaluate` or property display runs getters (func-eval) with side effects, including network calls. | M | M | Capture fields and auto-properties only; disable implicit function evaluation; no `evaluate` requests issued with expressions derived from model output. | Gimli | Exp 6 |
| T-DB-4 | E / I | The test run reaches **real** environments: `DefaultAzureCredential` picks up the developer's `az` login, config points at real Service Bus / App Configuration / Key Vault / Entra endpoints. | M | H | Run tests with a scrubbed environment: unset `AZURE_*`, `AZURE_CONFIG_DIR` pointed at an empty temp dir, no managed identity endpoint. Preflight check rejects resolved config containing non-loopback endpoints (`*.windows.net`, `*.azure.com`, `*.azconfig.io`, `*.vault.azure.net`, `login.microsoftonline.com`, `*.servicebus.windows.net`) and aborts. Preferred: run inside a container with loopback-only networking to the emulators. Emulators only, never real environments. | Gimli | Exp 6 |
| T-DB-5 | E | Running tests or loading the solution with MSBuild executes code from the benchmark repo (targets, analyzers, source generators, test code) on the workstation. | L | M | The benchmark repo is internal and trusted to the same degree as a normal local checkout. Same scrubbed environment as T-DB-4; checkouts under `.prtool/checkouts/`, deleted after use. Applies to Exp 5 (Roslyn `MSBuildWorkspace`) as well. | Gimli | Exp 5/6 |

### 4.8 Local web viewer exposure (TB4) **[M1, constraints set in M0]**

Assume no authentication and a single-user workstation. The real attackers are other web pages open in the same browser and other local users or processes.

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-WV-1 | I | API or dev servers bind to all interfaces and are reachable from the LAN or VPN. | M | H | Kestrel binds explicitly to `http://127.0.0.1:<port>` (and `[::1]` if needed), never `0.0.0.0`, `*` or `+`. React dev server: no `--host`; `server.host` stays `localhost`. Blazor host: same Kestrel rule. Aspire dashboard (if used) stays on loopback. A startup assertion refuses non-loopback bindings. | Legolas | M1 |
| T-WV-2 | S / I | DNS rebinding: a malicious site resolves its hostname to 127.0.0.1 and reads the API from the browser. | L | H | `AllowedHosts` set to `localhost;127.0.0.1;[::1]` (Host header filtering on). | Legolas | M1 |
| T-WV-3 | T | Cross-site request forgery from any open web page to state-changing endpoints (mark ranges reviewed, edit comments, trigger authoring and spend). | M | M | No wildcard CORS; allow only the two local viewer origins. State-changing endpoints require `Content-Type: application/json` plus a custom header (forces a preflight), and a per-launch random token printed by `prtool` and held by the viewer. No GET endpoints with side effects. | Legolas | M1 |
| T-WV-4 | I | API serves arbitrary files (path traversal through `Path` in anchors or snapshot routes). | M | H | API resolves files only through the store by (PR ref, path, side) from the manifest; no direct filesystem path from request input; canonicalise and assert containment under the snapshot root. | Legolas, Gimli | M1 |
| T-WV-5 | T | XSS from `PrStory` text or diff content. | M | H | See T-PI-2. Diff content rendered as text, never HTML. | Legolas | M1 |

### 4.9 Supply chain (A10)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-SC-1 | T / E | Unpinned or floating dependencies, dependency confusion, or a malicious package version. | M | H | Follow the organisation's dependency-management policy: `global.json` pins the SDK; Central Package Management (`Directory.Packages.props`, `ManagePackageVersionsCentrally`); `RestorePackagesWithLockFile=true` with locked-mode restore in CI; `nuget.config` with `<clear/>` and package source mapping; NuGet Audit on (`NuGetAuditMode=all`), vulnerability warnings as errors in CI; CODEOWNERS covering dependency files (M0-plan WI-01). Local secret scan with gitleaks in CI and locally (ADR-0001 §8). | Gimli, Gandalf | M0 |
| T-SC-2 | T / E | JS front end (React viewer) pulls a compromised package or runs install scripts. | M | H | pnpm with committed `pnpm-lock.yaml`, `--frozen-lockfile` in CI, install scripts blocked except an explicit allowlist, a minimum release age for new versions. | Legolas | M1 |
| T-SC-3 | T | CI workflow compromise (mutable action tags, over-privileged `GITHUB_TOKEN`, secrets exposed to PR builds). | M | H | Pin third-party actions to full commit SHAs; `permissions: contents: read` by default; no repository secrets needed in M0 CI (no LLM or gh calls in CI; tests use synthetic fixtures and a fake LLM handler). | Gimli | M0 |
| T-SC-4 | T | **[forward]** `netcoredbg` or other downloaded tooling is tampered with. | L | H | Pin a version, verify the published checksum, store under `.prtool/tools/`. | Gimli | Exp 6 |

### 4.10 Coding-agent side channel (TB6)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-AG-1 | I | Squad agents, Claude Code or Copilot CLI read `fixtures/raw/`, `.prtool/` or `.env` while working and send the content to their model provider, outside prtool's redactor. | H | M | **O-2 resolved:** both Claude Code and GitHub Copilot route through the organisation's approved LLM gateway (details in `docs/private/`) and are approved for this repository's source, so the impact stays M. **Deny-read rules applied by the user** in `.claude/settings.json` and enforced: `fixtures/raw/**`, `.prtool/**`, `.env`, `.env.*`. Agents never read those paths (except `.env.example`). Agents debug against synthetic fixtures. If an agent must inspect a real snapshot, the user does it, or gives explicit approval for that read. Residual: the rules are recorded for Claude Code; an equivalent for Copilot CLI is not recorded, so Copilot sessions rely on the same instruction. | User, Coordinator | M0 |

## 5. Residual risks and open items

All four open items were answered by the user on 2026-12-09 (`.squad/decisions.md`, "LLM egress approvals", and the user directive "O-2 resolved, O-4 confirmed").

- **O-1 APPROVED.** The LiteLLM "source code" approval also covers PR titles, PR bodies and commit messages from the same repository. Condition: the single switch that omits PR body and commit messages **stays in the code and is on by default** (they are sent). Redaction still applies before anything leaves the machine. Work-item home: M1 Authoring prompt builder (M0-plan §7).
- **O-2 RESOLVED.** Claude Code and GitHub Copilot are both approved and trusted for this repository's source, and both route through the organisation's approved LLM gateway (details in `docs/private/`). Coding-agent routing is the organisation's configuration, not prtool's: `llm.allowedHosts` governs only prtool's own calls. The user has also applied the deny-read rules for `fixtures/raw/**`, `.prtool/**`, `.env` and `.env.*` in `.claude/settings.json` (T-AG-1).
- **O-3 APPROVED.** Exp 6 may send captured variable values for narration. Condition: locally run tests against emulators only, never production data, and **every safeguard stays**: redaction (E6), depth and size caps (T-DB-2), a scrubbed environment and the check that rejects non-local endpoints (T-DB-4).
- **O-4 APPROVED (confirmed).** An LLM judge may interpret human reviewer comments when scoring retro-authored stories. Conditions: **deterministic scoring stays the primary metric**; judge scores are **reported separately and labelled**. Enforced by the `Scoring` / `Scoring.Judge` split in ADR-0001 §4 (the judge sends only `RedactedText` and is never referenced by `Authoring` or `Web.Api`).
- Pending confirmation (not an approval question): Galadriel confirms in M0-plan WI-08 whether the gateway offers an OpenAI-compatible endpoint or needs the Anthropic Messages format. It changes the client adapter only, not the egress controls.
- Residual (T-CR-8): a process running as the user can edit `prtool.local.json` and widen the allowlists. Accepted: such a process already holds the user's credentials. The change is made visible (path, SHA-256 and values printed on every egress command; SHA-256 in the egress audit). Recommended to the user: Claude Code deny rules `Edit(./prtool.local.json)` and `Write(./prtool.local.json)`.
- Residual (`prtool purge`, §1.1 item 7): purge checks the real paths of the solution root and each target before the confirmation prompt, and again immediately before each delete (root still resolves to the same real path; target still a directory, not a link, with the same real path). A window remains after that re-check, and it lasts as long as `Directory.Delete`'s whole recursive walk, so it grows with the size of the tree. If a process swaps a parent (for example fixtures/) for a link during the walk, the rest of the delete is redirected through the link. The walk follows links at every level, so it can reach any directory the user can write (Faramir probes Q13 and Q16: about 197 of 200 victim directories outside the root were deleted). Accepted only on two assumptions: no other user can write to the solution root, fixtures/ or .prtool, and a same-user process could already delete those paths itself. Do not run purge in a checkout that other users can write to. The real fix is a handle-based delete: open each directory with `openat` and `O_NOFOLLOW`, then remove entries with `unlinkat` relative to that handle. It is on the hardening backlog (Faramir WI-06 B2-r, M1 and A-2).
- Residual (T-PII-4, macOS ACLs): on macOS an access control list inherited from a parent directory (an inheritable entry on the checkout or a folder above it) can grant other users access (read, and also write or delete) to `fixtures/raw/` and `.prtool/` beyond the 0700/0600 mode bits. .NET `UnixFileMode` reports only the mode bits, so neither the writers' checks (M0-plan WI-05, WI-06, WI-07s-a) nor their tests detect it. Accepted for M0: the tool runs on a single-user developer machine under `~/dev`. The user can check with `ls -led <root> <root>/.prtool <root>/fixtures <root>/fixtures/raw` (`-d` lists the directories themselves); any numbered access control entry, especially one marked `inherited`, means this residual applies; a code check (for example `acl_get_file` on the created directories) is a possible follow-up, not an M0 criterion. Raised by Faramir (WI-06 sign-off, advisory A8).
- Residual: prompt injection cannot be eliminated. The design relies on validators, the deterministic classification floor and "review aid only", not on the model resisting injection.
- Residual: detectors miss secrets that do not fit a pattern (low-entropy passwords, bespoke formats) and over-redact some benign values. Over-redaction is the accepted failure direction.

## 6. M0 security checklist (Elrond review gate)

Apply to every M0 PR. A "no" on any item blocks the PR unless Faramir records an exception in `.squad/decisions`.

**Secrets and credentials**

- [ ] No hardcoded secrets, keys, tokens, connection strings or real tenant/client ids anywhere in the diff (code, config, tests, docs). Test values are obviously fake or use the documented emulator well-known values.
- [ ] Tokens come only from the environment, the OS keychain or `gh`'s / git's own store. Never passed on argv or in URLs, never written to disk.
- [ ] LLM credential headers come only from `ANTHROPIC_CUSTOM_HEADERS` and appear only on the outbound request to the allowlisted host; never in logs, caches, captures, the audit, files or `.squad/`.
- [ ] No log, exception message, OTel attribute, console line or debug capture can contain a token, key, credential header or prompt content. Startup checks report presence only.
- [ ] The gh wrapper is read-only (subcommand allowlist, GET only) and limited to the repository allowlist (`allowedRepositories` in `prtool.local.json`; no default in code; missing or empty fails closed).
- [ ] Git access is read-only (an empty bare repository plus one `--depth=1` fetch of the merge-base and head SHAs from the allowlisted repository; never clone, never push; `core.hooksPath` set to an empty directory; no external diff drivers or textconv).
- [ ] `prtool.local.json` is found only by the fixed location rule (`--config`, else the prtool solution root; never the current directory, `git rev-parse` or an environment variable); symlinks, group/other-writable files and paths under `fixtures/` or `.prtool/` are refused; the path, SHA-256 and effective allowlists are printed on every egress command (T-CR-8).
- [ ] LLM base URL (`ANTHROPIC_BASE_URL`) is HTTPS and its host is on the allowlist (`llm.allowedHosts` in `prtool.local.json`; no default in code; missing or empty fails closed); redirects to other hosts refused; TLS validation is never disabled.
- [ ] gitleaks (CI and local) reports nothing.

**Data handling**

- [ ] No files added under `fixtures/` other than `fixtures/synthetic/` and `fixtures/README.md` (the WI-01 CI check enforces this). No real snapshot content (code, identifiers, reviewer names) is quoted in tests, docs, commit messages or PR descriptions.
- [ ] `.gitignore` security section intact (`fixtures/raw/`, `.prtool/`, `.env*`, key-material extensions), and the public-repo section intact (`docs/private/`, `prtool.local.json`).
- [ ] Public repository: no tracked file (code, tests, docs, config, commit messages, PR descriptions) names the benchmark repository, its PR numbers or titles, internal hostnames (including the LLM gateway host) or internal people or teams. Those live only in `docs/private/`. No allowlist value is hardcoded in code.
- [ ] Fetch drops commit emails, skips denylisted binary and key-material files, writes `security-findings.json` without values, and prints `SECURITY:` lines with the distinct exit code.
- [ ] `.prtool/` and `fixtures/raw/` are created with owner-only permissions; `.prtool/redaction.key` is 0600 and its value is never output.
- [ ] Work item text is not fetched. Eval-only data is never an input to authoring.

**Egress and redaction**

- [ ] Every LLM call goes through the redactor; the client API accepts only `RedactedText`. Redactor failure aborts the call (fail closed).
- [ ] `RedactedText` is constructible only inside `PrTooling.Redaction` (sealed non-record class, internal constructor, `InternalsVisibleTo` only `PrTooling.Redaction.Tests`, not deserialisable).
- [ ] Responses are scanned before they reach the cache, debug captures or `PrStory`.
- [ ] Egress audit entry written per call (hashes and counts, no content).
- [ ] Cache key includes the redaction policy version.
- [ ] Canary test is present and green: planted fake secrets never appear in outbound request bytes, cache, debug capture, logs or audit.

**Evaluation integrity**

- [ ] `PrTooling.Authoring` has no reference to the eval-only loader or types; an architecture test enforces it.
- [ ] Commits whose author **or** committer date is at or after `T` (the first review or inline review comment, bots included), compared as UTC instants, are classified eval-only; Bugbot block stripped.
- [ ] (From M1) The LLM judge lives in `PrTooling.Scoring.Judge`, is never referenced by `Authoring` or `Web.Api`, sends only `RedactedText`, and its scores are reported separately and labelled; `PrTooling.Scoring` (deterministic, primary) does not reference `Llm`.
- [ ] No line-content hash in `PrStory`/`ReviewState` or any export; HunkRefs and fingerprint are content-blind (`h1-`, `f1-`, `dfp1-`).

**Supply chain and CI**

- [ ] SDK pinned in `global.json`; CPM on; lock files committed; locked-mode restore in CI; NuGet Audit on; package source mapping configured.
- [ ] Actions pinned to SHAs; workflow `permissions` minimal; CI uses no secrets and makes no network calls to GitHub APIs or the LLM.

**Output safety (whenever `PrStory` text is rendered, from M1)**

- [ ] Markdown sanitised, raw HTML off, link schemes allowlisted, no remote images, CSP set.
- [ ] Servers bind to loopback only; `AllowedHosts` restricted; no wildcard CORS; state changes need the custom header and launch token.
