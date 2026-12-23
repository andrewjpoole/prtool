# Threat model: evolved-pr-tooling (M0, with forward notes for Exp 6)

Status: draft v1, revised 2026-12-09 to reconcile with ADR-0001, `docs/schema/README.md` and `docs/M0-plan.md`; revised again 2026-12-09 by Bilbo (assigned successor) to clear Elrond's review and record the user's approvals (O-1 to O-4), the deny-read rules, the read-only git fallback and the Claude Code LLM configuration; revised again 2026-12-09 by Gimli (assigned successor) to clear Elrond's re-review (RR1, RR3, RR4, RR5; advisory A4); revised 2026-12-10 by Bilbo for the public repository (WI-00): benchmark specifics moved to the untracked `docs/private/benchmark.md`, allowlists sourced from the local `prtool.local.json`, no control changed; revised 2026-12-10 by Gandalf (assigned successor) to clear Faramir's WI-00 BLOCK and Elrond's WI-00 REJECT: new T-CR-8 (configuration file tampering and planting), T-AG-1 and O-2 wording. Owner: Faramir (Security). Reviewers: Gandalf (architecture), Elrond (review gate). **Amended 2026-12-23 (Gandalf) for the CLI-first decision (ADR-0002):** prtool has no LLM client, so the LLM egress threats are n/a, redaction is deferred, and a new residual (T-AG-2) covers the host agent.
Scope: milestone M0 in `docs/PLAN.md` §10 (scaffold, CI, `PrStory` schema and validator, `prtool fetch`, snapshots of the benchmark core, the gh startup check, and the CLI commands the host agent calls: `hunks`, `coverage`, `validate`). The earlier scope items "LLM auth startup checks" and "LLM client with debug capture and cache" are retired (ADR-0002). Exp 1 to Exp 6 are covered only where M0 design choices constrain them, and are marked **[forward]**.

> **Row status.** Every threat row below carries a status in its Mitigation cell: **active** (in force), **deferred** (redaction; returns if the ADR-0002 conditions are not confirmed) or **n/a** (retired with the LLM client). A row's detail text may still describe the retired design; the status governs.

> **CLI-first reading note (ADR-0002).** The data-flow diagram in section 3 and every mention below of the LLM gateway, `ANTHROPIC_*`, the redactor-before-egress rule, the egress audit, cache or debug capture describe the retired in-process client. Read them as n/a. What remains in force: `gh` and git access (T-CR-1 to T-CR-3, T-CR-6 to T-CR-8), snapshots and the author/eval split (T-EV, T-PII), supply chain, and T-AG-1 and T-AG-2 for the host agent.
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
| A2 | (n/a since CLI-first, see ADR-0002) LLM gateway credentials: the header values in `ANTHROPIC_CUSTOM_HEADERS`, and the base URL in `ANTHROPIC_BASE_URL` (shared with the user's Claude Code configuration) | Secret | Spend, and access to an approved egress channel for source code. Because they are the user's Claude Code credentials, a leak also exposes the user's coding-agent access. |
| A3 | Raw PR snapshots (`fixtures/raw/`) | Confidential (private source, customer-adjacent identifiers, employee personal data) | Private IP; may contain client ids, tenant names, test data, accidentally committed secrets. |
| A4 | Secrets that happen to be inside PR diffs | Secret (third-party) | If a real secret is in a merged PR, it is already a leak that needs rotation; the tool must not spread it further. |
| A5 | Evaluation-only data (reviews, inline comments, post-review fixup commits) | Confidential + **integrity-critical** | Leaking it to the retro-author silently invalidates every experiment result. |
| A6 | (n/a since CLI-first, see ADR-0002) Prompts, LLM responses, response cache, debug captures (`.prtool/`) | Confidential | Contains (redacted) source and model output derived from it. |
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
                                                        PrStory (stories/<owner>/<repo>/<n>/, TB2; outside .prtool/, ADR-0002)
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
- **TB3** n/a since CLI-first, see ADR-0002. prtool opens no model connection. The only network traffic prtool makes is `gh` and the read-only git fallback (TB1). Model traffic belongs to the host agent (TB6).
- **TB4** Loopback HTTP between the API and browser viewers. Any web page open in the same browser, and any local process, can reach loopback.
- **TB5** **[forward]** Test process to emulators. Must never cross to real environments.
- **TB6** Coding agents (the engineer's approved Claude Code or Copilot) operating on the working tree and calling prtool commands. Under CLI-first this is the **only** path to a model: what the agent reads is what its provider receives, and prtool has no redactor in that path (redaction is deferred). The controls are the user's assumption (see T-AG-2), the deny rules and the leak rule in ADR-0002.

## 4. Threats (STRIDE)

Likelihood (L) and Impact (I): H / M / L. Owner is the agent expected to implement the mitigation. "M0" means it must land before the M0 gate.

### 4.1 Credential handling (A1, A2)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-CR-1 | I | gh token (LLM gateway credential headers are n/a since CLI-first, see ADR-0002) written to logs, OTel spans, exception messages, debug captures, console output, the cache, the egress audit or `.squad/`. | M | H | **Status: active** for the gh token and for everything prtool prints (stdout and **stderr are now model input**, so no token or header value may appear in either); gateway headers, cache, egress audit and test 39 are n/a. Our process never reads the gh token (gh uses its own store). Gateway header values held only in memory and attached only to the outbound request to the allowlisted host. Never log or format them: no `ToString()` overrides that include them, no structured-log properties. Startup check reports "present" or "missing", never the value, prefix, suffix or length. `HttpClient` header logging stays redacted (the .NET default); do not enable header-value logging. OTel: no request/response bodies, no headers; URLs must carry no credentials. Canary test (redaction-spec §8 test 39) asserts a planted gh token appears nowhere and planted gateway headers appear only on the outbound LLM request. | Gimli, Galadriel | M0 |
| T-CR-2 | I | Token visible in process list or shell history because it is passed as a command-line argument or embedded in a git remote URL. | M | H | Never pass tokens on argv or in URLs. `prtool` calls `gh` and lets `gh` use its own credential store; the git fallback relies on the user's existing git credential setup (T-CR-7). If a child process needs a credential, it gets it from its own store, never from prtool. | Gimli | M0 |
| T-CR-3 | E | gh token has broad `repo` (write) scope; a bug or injected instruction causes a write (comment, label, merge, push). | L | H | The gh wrapper is **read-only by construction**: allowlist of subcommands (`gh auth status`, `gh pr view`, `gh pr diff`, `gh api` with GET only). Reject `-X`/`--method` other than GET, `-f`/`-F` body fields, and `graphql` mutations. Repository allowlist from `allowedRepositories` in the gitignored `prtool.local.json` (M0: the benchmark repository only). No default in code; a missing file or empty list fails closed before any gh or git call (M0-plan WI-05). Exp 4 "export to GitHub" is a separate, explicitly confirmed path, out of M0. | Gimli | M0 |
| T-CR-4 | | LLM base URL redirected to a non-approved host. | | | n/a since CLI-first, see ADR-0002. | | |
| T-CR-5 | | Reuse of the Claude Code configuration copies credentials. | | | n/a since CLI-first, see ADR-0002. prtool reads no `ANTHROPIC_*` variables and holds no model credentials. | | |
| T-CR-6 | D | Auth failure surfaces as a stack trace that includes request details. | M | L | **Status: active** for the gh check, and its one-line message is model input; the `ANTHROPIC_*` part is n/a. Startup checks catch auth errors and print a single actionable line (`gh auth login`, or set `ANTHROPIC_BASE_URL` / `ANTHROPIC_CUSTOM_HEADERS`). No stack traces for auth problems (`docs/PLAN.md` §4.3). | Gimli, Galadriel | M0 |
| T-CR-7 | E / I | The git fallback for truncated diffs (user decision E) writes to the remote (push), rewrites remotes or credentials, runs repository-supplied code (hooks, external diff drivers, textconv), or fetches from a non-allowlisted source. | L | H | Git access is **read-only** and limited to two commits: `init --bare` of an empty repository under `.prtool/git/<owner>/<repo>/`, then one `git fetch --depth=1 --filter=blob:none https://github.com/<allowlisted owner/repo>.git <mergeBaseSha> <headSha>` (merge base from the gh compare call), plus local read commands (`rev-parse`, `diff`, `cat-file`, `show`) on that repository. Reject `clone`, `push`, `remote add`/`set-url` and `config` writes from input, `submodule`, a fetch without `--depth=1` or with any other refspec, and URLs that embed credentials or are not allowlisted. Argument list, no shell; `GIT_TERMINAL_PROMPT=0`; `-c core.hooksPath=<empty dir>` on every invocation and an empty template directory (no hooks); diffs computed with `--no-ext-diff --no-textconv`. A fake-runner test asserts the fetch arguments contain `--depth=1` and exactly the two SHAs (M0-plan WI-07 (d)). The two commit objects carry emails; see §1.1 item 2 and T-PII-2. Uses the user's existing git credentials; prtool never reads or passes a token. The manifest records that git produced the diff (M0-plan WI-06, WI-07). | Gimli | M0 |
| T-CR-8 | T | `prtool.local.json` is the only source of the repository allowlist, and it is a local, unreviewed file. (a) A file planted in a repository that prtool runs inside (a benchmark checkout, the git fallback store under `.prtool/`, a later Exp 5/6 head checkout) is picked up and widens the allowlists. (b) A process running as the user, including a coding agent steered by injected PR content, edits the file to add a repository. | M | H | **Fixed location rule** (ADR-0001 §2.1): `--config <path>`, otherwise `prtool.local.json` in the prtool solution root found by walking up from `AppContext.BaseDirectory` to `PrTooling.slnx`, otherwise fail closed. Never the current directory, never `git rev-parse`, never an environment variable. This closes (a). **File checks:** refuse a resolved path containing a `fixtures` or `.prtool` directory, a symbolic link, or (Unix) a group- or other-writable file; exit code 2. **Tamper visibility:** every command that uses an allowlist prints the config path, its SHA-256 and the effective values to stderr before its first gh or git call. **Required in the authoring-session example settings** (M0-plan WI-20; ADR-0002): Edit and Write denies for `prtool.local.json`, `.claude/**`, the retro-author skill file, `.github/instructions/**` and `.mcp.json`, because the authoring agent calls prtool and has Edit/Write, so injected PR text must not reach the allowlist, the skill or its own settings. For the engineer's other sessions the same deny list is recommended, not applied by the team (`.claude/settings.json` is user-owned). **Residual, accepted:** none of this stops (b) by a same-user process outside the authoring session. Such a process can already use the user's gh and git credentials in its environment, so the file is not the weakest point; the controls above make the change visible, the deny rules (if applied) do not cover shell writes, and on Windows the mode check is skipped. Tests: M0-plan WI-05 (e) (planted file, symlink, mode, `fixtures`/`.prtool` paths, no solution root). | Gimli | M0 |

### 4.2 Secrets inside PR diffs (A4)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-SD-1 | I | A secret in a PR diff or touched file reaches the model. | M | H | **Deferred (redaction).** prtool no longer sends anything. The agent reads the PR through prtool under the engineer's own permissions (the user's assumption, T-AG-2). If the assumption is not confirmed, the redactor returns as a filter in `prtool fetch` (`docs/security/redaction-spec.md`). | Faramir | deferred |
| T-SD-2 | I | A secret in a merged PR goes unnoticed (nobody rotates it). | M | H | **Status: deferred** (no fetch-time scan in M0; replaced by the pinned gitleaks run over the snapshot before authoring, ADR-0002 condition (d)). Design if it returns: `prtool fetch` scans the diff and touched files, prints a `SECURITY:` line per finding immediately, writes `security-findings.json` (no values) and exits with a distinct code (redaction-spec §6). The user reports it through the organisation's normal security incident route; the tool does not rotate anything. Removed (`-`) lines count: the secret is still in git history. | Gimli | M0 |
| T-SD-3 | I | The finding record itself leaks the secret (value, prefix/suffix, unsalted hash). | M | H | **Status: deferred** (no findings file in M0). Design if it returns: findings carry category, location, detector and an HMAC-derived placeholder id only. No partial values. | Gimli | M0 |
| T-SD-4 | I | Key material committed as a binary file (for example a `.pfx` test certificate added by a client-certificate authentication PR) is stored or sent. | M | H | **Status: active** for the file-type exclusion at fetch (M0-plan WI-07; excluded files are never stored or served by `hunks`); the `CERTIFICATE_BLOB` redaction is deferred. File-type denylist at fetch: never store, never send; recorded as excluded. Excluded text files keep only line-preserving `EXCLUDED_FILE` placeholders in `diff.patch`, including the hunk-header function context, which git can fill with a key line (redaction-spec §3.8). Long base64 blobs next to cert/key identifiers are redacted (redaction-spec §3.2 `CERTIFICATE_BLOB`). | Gimli | M0 |
| T-SD-6 | I | A hash of line content in a derived, shareable artefact (`PrStory` HunkRef or diff hash) lets someone who sees the redacted hunk brute-force a low-entropy secret on the redacted line. | M | H | **Status: active** (the schema and validator invariants are unchanged; `hunks` prints the same refs). HunkRefs and diff binding are content-blind: `h1-`/`f1-` over paths and hunk-header numbers, `dfp1-` over file entries, hunk positions and prefix characters only (`docs/schema/README.md` §4). Content binding via `prRef` SHAs. Raw `diffSha256` and file hashes stay local in the manifest. Callers that validate a story against a snapshot must also check that `prRef` equals the manifest's `prRef`, since the fingerprint alone does not bind content. | Gandalf, Gimli | M0 |
| T-SD-5 | D | Crafted PR content causes catastrophic regex backtracking in the detector (ReDoS), stalling fetch or authoring. | L | M | Detectors use `RegexOptions.NonBacktracking` where supported, otherwise a match timeout. On timeout or on lines longer than the cap, fail closed (redact the whole line). Redaction engine and §3.9 limits: M0-plan WI-R1. | Galadriel | M0 |

### 4.3 PII minimisation in fixtures (A3)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-PII-1 | I | Raw snapshots are committed or pushed (this repo may be shared more widely than the source repo). | M | H | `.gitignore` default-denies `fixtures/*` except `fixtures/synthetic/`; `fixtures/raw/` is listed explicitly. Elrond's gate rejects any PR adding files under `fixtures/` other than synthetic ones. CI check (M0-plan WI-01): the build fails if any tracked file under `fixtures/` is outside `fixtures/synthetic/` and is not `fixtures/README.md`. gitleaks (WI-01) covers detector hits in committed content. A pre-commit hook for the same path check is deferred (M0-plan §8). | Elrond, Gimli | M0 (WI-01) |
| T-PII-2 | I | Employee personal data (commit emails, names, reviewer identities) held without need. | H | L | **Status: active** for the field allowlist (no email field is written) and the git fallback bounds; **deferred** for emails inside free text (title, body, commit messages), which are not scanned in M0 and stay in the snapshot. That free-text part is a residual (ADR-0002 condition (c)). Drop emails at fetch from everything written to the snapshot. Keep logins locally; pseudonymise reviewers in anything shared. Bounded exception: when the git fallback runs, the two fetched commit objects (merge base and head) in `.prtool/git/<owner>/<repo>/` carry author and committer emails. They stay there (0700), are never copied into the snapshot, and are deleted by `prtool purge` (§1.1 items 2 and 7; M0-plan WI-07). | Gimli | M0 |
| T-PII-3 | I | Customer-adjacent identifiers (client ids, tenant ids, tenant names, webhook URLs pointing at real customers, test data with real-looking emails or phone numbers) reach the LLM or shared write-ups. | M | M | **Status: deferred** (the redactor is dormant). Residual, not n/a: customer-adjacent identifiers in a diff reach the host agent's provider (ADR-0002 conditions (c) and (e): no real customer data in the benchmark). Redactor PII and identifier categories (emails, UK phone numbers, sort codes and account numbers, IBANs, card PANs, keyword-context GUIDs, non-test webhook hostnames as a flag). Write-ups (Bilbo) quote only synthetic or redacted snippets. | Galadriel, Bilbo | M0 |
| T-PII-4 | I | Snapshots copied off the machine by backup or sync (iCloud Desktop/Documents, Time Machine to shared media, Dropbox). | L | M | **Status: active** for locations and permissions; the `redaction.key` part is deferred (WI-07s-a, not started). Keep the repo outside synced folders (`~/dev` is fine). `.prtool/`, `fixtures/raw/` and `stories/` created with owner-only permissions (0700 dirs, 0600 files). The redaction key `.prtool/redaction.key` is created by the file-backed `IRedactionKeyProvider` in `PrTooling.Cli` (M0-plan WI-07s-a, after the canonical `.prtool` check): 32 random bytes, mode 0600 at creation inside a 0700 `.prtool/`, reused on later runs, fail closed if unreadable, value never output. FileVault assumed on. Residual (macOS ACLs): an access control list inherited from a parent directory can grant other users access beyond the 0700/0600 mode bits; `UnixFileMode` and the mode tests do not see ACLs (§5). | Gimli (perms, key provider), user | M0 |

### 4.4 LLM egress scope (A2, A3, A6): n/a since CLI-first, see ADR-0002 (except T-EG-1 data minimisation and T-EG-3 egress record, which remain as residuals)

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-EG-1 | I | Data minimisation: what is sent to a model is no longer decided by prtool's prompt builder and redactor. | M | M | **Status: residual, not n/a.** The host agent reads whatever the prtool commands return, plus whatever else its session allows. Minimisation now rests on ADR-0002's conditions (c) and (e) and on the authoring-session allowlist (`hunks` is the only data path). | Faramir | M0 |
| T-EG-2 | | Retired LLM egress threat. | | | n/a since CLI-first, see ADR-0002. | | |
| T-EG-3 | R | There is no record of what left the machine (the egress audit is retired). | M | M | **Status: residual, not n/a.** prtool cannot see what the agent sends. The only record is the authoring-session transcript, kept by the engineer and checked in WI-21, plus the model and instruction-file version per result. | Faramir | M0 |
| T-EG-4 | | Retired LLM egress threat. | | | n/a since CLI-first, see ADR-0002. | | |
| T-EG-5 | | Retired LLM egress threat. | | | n/a since CLI-first, see ADR-0002. | | |

### 4.5 Prompt injection from PR content into the retro-author (A7)

PR titles, bodies, commit messages, code comments, string literals and test data are attacker-influenceable (any contributor, or content pasted from outside). Treat them as untrusted data in every prompt.

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-PI-1 | T | Injected text steers the retro-author to classify a significant change as Trivial or to leave it out of the narrative, hiding it from the reviewer. | M | H | Coverage validator (every changed line in exactly one `Change`, every `Change` in a `Group` or `Ungrouped`) cannot be bypassed by model output. Deterministic classifier (Exp 2a) runs first; the LLM may not downgrade a hunk that the deterministic layer or a sensitivity rule marks significant (auth, crypto, config, infra, dependency files). Viewer always offers "show everything". FCA note in §1: review aid only. | Galadriel, Gandalf | M0 (validator), M1 (classifier) |
| T-PI-2 | T / I | Injection makes the model emit markdown that exfiltrates data when rendered (remote image URLs carrying content in the query string) or runs script in the viewer (XSS). | M | H | Treat `PrStory` text as untrusted. Markdown rendered with raw HTML disabled and sanitised output; link schemes allowlisted (`pr://`, `comment://`, `group://` per `docs/schema/README.md` §7.2, plus `https://github.com/<allowlisted repo>`); no remote images. Strict Content Security Policy on both viewers: `default-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'`. | Legolas | M1 (viewer); schema constraints M0 |
| T-PI-3 | E | Injection (PR text, or prtool stdout and stderr, which are model input) drives the host agent's tool calls outside the snapshot or with side effects. | M | H | **Status: active.** The earlier claim that the author has no tools is **false** under CLI-first: the host agent has Bash, Edit and Write. Controls: the authoring-session allowlist (Bash limited to `prtool hunks`, `coverage`, `validate`; no `gh`, `git`, `curl`, shell or `env` wrappers; strict MCP config; clean working directory; Edit/Write only under `stories/**` with required denies on configuration files), as specified in ADR-0002 and tested in M0-plan WI-20 (a), (a2). The validator and coverage rules still apply to the output (T-PI-1). | Galadriel | [forward] |
| T-PI-4 | T | Delimiter breaking: PR content closes the prompt's data section and appends instructions. | M | M | **Status: active** for Bugbot stripping (WI-06); the per-request fences are **n/a** (prtool builds no prompt); the instruction file states that PR content is data (WI-20). Strip the Cursor Bugbot block at fetch, failing closed on an unterminated block (M0-plan WI-06). Wrap untrusted content in clearly delimited, per-request random fences; state in the system prompt that fenced content is data (M1 Authoring prompt builder, M0-plan §7 forward note). Prompt injection is not fully preventable; the controls that matter are T-PI-1 and T-PI-2, which hold even when the model is fooled. | Gimli (stripping), Galadriel (fences) | M0: Bugbot stripping (WI-06). M1: fences |

### 4.6 Evaluation-data leak to the retro-author (A5, integrity)

This is an integrity property, not a confidentiality one, but it is a **must-not**: one leak silently invalidates the experiment.

| ID | STRIDE | Threat | L | I | Mitigation | Owner | When |
|---|---|---|---|---|---|---|---|
| T-EV-1 | T | Reviews, inline comments or eval-only commits reach the authoring prompt through a shared loader, a "load everything" convenience method, or the cache. | M | H | **Status: active** (split and architecture test; the egress-audit sentence is n/a, replaced by the WI-18 DI test and the canary test on stdout, stderr, exit messages and manifest output of every command the session can run). Snapshot split **on disk** (`author-visible/` and `eval-only/` directories) and **in types** (`AuthorVisibleSnapshot` has no member that can reach eval-only data; `PrTooling.Authoring` does not reference the eval loader). An architecture test asserts the dependency rule. Egress audit records which snapshot partitions fed each prompt. | Gandalf, Gimli, Samwise | M0 |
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
| T-AG-2 | I / T | **Host agent egress and eval leak.** prtool no longer egresses, but the host agent can: it sends what it reads to its provider, and it has its own file, shell and web tools, so it could also read review comments or post-review commits and invalidate an experiment. | M | M | **Status: active; open until the conditions hold.** **(1) Conditions before any run on real PRs (ADR-0002), all required:** (a) the provider's terms cover the benchmark repository's data class; (b) the agent runs through the approved gateway or account; (c) "can view on GitHub" is not a data-protection basis (commit author names and emails, customer-adjacent test data); (d) the pinned gitleaks runs over the snapshot before authoring; (e) the benchmark has no real customer data; (f) security or compliance confirms in writing, or a named risk owner accepts the risk. The user's assumption (an engineer's approved agent may read what the engineer may view, in the engineer's own session) is one input, not the control. **(2) The leak rule (ADR-0002):** the authoring session is an allowlist (Bash limited to `prtool hunks`, `coverage`, `validate`; strict MCP config; clean working directory; Edit/Write only under `stories/**` with required denies on configuration files; no web), not a deny list. Copilot is not permitted for authoring until WI-20 shows an equivalent control. The settings are tested with bypass probes (M0-plan WI-20 (a2)) and a transcript is checked in WI-21. **(3)** Record model and instruction-file version with every result. **Residual:** the settings are client configuration, so a mistake in them reopens the bypasses; Copilot's controls are weaker or unconfirmed. Not accepted by this document: the risk stays open until condition (f). Not regulatory guidance. | Gandalf, Galadriel, Faramir | M0 |

## 5. Residual risks and open items

All four open items were answered by the user on 2026-12-09 (`.squad/decisions.md`, "LLM egress approvals", and the user directive "O-2 resolved, O-4 confirmed").

- **O-1 to O-4 (2026-12-09 approvals):** superseded by ADR-0002. O-1 (PR text under the LiteLLM approval) and O-4 (LLM judge) concerned prtool's own LLM calls, which no longer exist. O-2 (Claude Code and Copilot are approved and trusted for the repository's source) is now the basis of the user's assumption in T-AG-2, to be confirmed with their security or compliance team. The user has applied deny-read rules for `fixtures/raw/**`, `.prtool/**`, `.env` and `.env.*` in `.claude/settings.json` (T-AG-1). **O-3** (Exp 6 variable values sent for narration) stays as a forward item: its safeguards, including the trace redactor (E6), are preconditions of Exp 6 because the host agent will read the trace.
- **Open (user):** ADR-0002's conditions (a) to (f) must hold before runs on real PRs, including written confirmation from security or compliance or a named risk owner (T-AG-2).
- **Residual (T-EG-1, T-EG-3):** data minimisation and the record of what left the machine are lost with the in-process client and are not replaced by prtool; see their rows.
- **Residual (T-PII-2):** emails and names inside free text (PR title, body, commit messages) are not scanned in M0.
- Residual (T-CR-8): a process running as the user can edit `prtool.local.json` and widen the allowlists. Accepted: such a process already holds the user's credentials. The change is made visible (path, SHA-256 and values printed on every command that uses it). Required in the authoring-session settings, recommended for the engineer's other sessions: Edit and Write denies for `prtool.local.json`.
- Residual (T-PII-4, macOS ACLs): on macOS an access control list inherited from a parent directory (an inheritable entry on the checkout or a folder above it) can grant other users access (read, and also write or delete) to `fixtures/raw/` and `.prtool/` beyond the 0700/0600 mode bits. .NET `UnixFileMode` reports only the mode bits, so neither the writers' checks (M0-plan WI-05, WI-06, WI-07s-a) nor their tests detect it. Accepted for M0: the tool runs on a single-user developer machine under `~/dev`. The user can check with `ls -led <root> <root>/.prtool <root>/fixtures <root>/fixtures/raw` (`-d` lists the directories themselves); any numbered access control entry, especially one marked `inherited`, means this residual applies; a code check (for example `acl_get_file` on the created directories) is a possible follow-up, not an M0 criterion. Raised by Faramir (WI-06 sign-off, advisory A8).
- Residual: prompt injection cannot be eliminated. The design relies on validators, the deterministic classification floor and "review aid only", not on the model resisting injection.
- Residual: detectors miss secrets that do not fit a pattern (low-entropy passwords, bespoke formats) and over-redact some benign values. Over-redaction is the accepted failure direction.

## 6. M0 security checklist (Elrond review gate)

Apply to every M0 PR. A "no" on any item blocks the PR unless Faramir records an exception in `.squad/decisions`.

**Secrets and credentials**

- [ ] No hardcoded secrets, keys, tokens, connection strings or real tenant/client ids anywhere in the diff (code, config, tests, docs). Test values are obviously fake or use the documented emulator well-known values.
- [ ] Tokens come only from the environment, the OS keychain or `gh`'s / git's own store. Never passed on argv or in URLs, never written to disk.
- [ ] No log, exception message, OTel attribute, console line or debug capture can contain a token, key, credential header or prompt content. Startup checks report presence only.
- [ ] The gh wrapper is read-only (subcommand allowlist, GET only) and limited to the repository allowlist (`allowedRepositories` in `prtool.local.json`; no default in code; missing or empty fails closed).
- [ ] Git access is read-only (an empty bare repository plus one `--depth=1` fetch of the merge-base and head SHAs from the allowlisted repository; never clone, never push; `core.hooksPath` set to an empty directory; no external diff drivers or textconv).
- [ ] `prtool.local.json` is found only by the fixed location rule (`--config`, else the prtool solution root; never the current directory, `git rev-parse` or an environment variable); symlinks, group/other-writable files and paths under `fixtures/` or `.prtool/` are refused; the path, SHA-256 and effective allowlists are printed on every egress command (T-CR-8).
- [ ] No model client, `ANTHROPIC_*` variable or model credential exists anywhere in prtool (ADR-0002).
- [ ] gitleaks (CI and local) reports nothing.

**Data handling**

- [ ] No files added under `fixtures/` other than `fixtures/synthetic/` and `fixtures/README.md` (the WI-01 CI check enforces this). No real snapshot content (code, identifiers, reviewer names) is quoted in tests, docs, commit messages or PR descriptions.
- [ ] `.gitignore` security section intact (`fixtures/raw/`, `.prtool/`, `stories/`, `.env*`, key-material extensions), and the public-repo section intact (`docs/private/`, `prtool.local.json`).
- [ ] Public repository: no tracked file (code, tests, docs, config, commit messages, PR descriptions) names the benchmark repository, its PR numbers or titles, internal hostnames (including the LLM gateway host) or internal people or teams. Those live only in `docs/private/`. No allowlist value is hardcoded in code.
- [ ] Fetch drops commit emails, skips denylisted binary and key-material files, writes `security-findings.json` without values, and prints `SECURITY:` lines with the distinct exit code.
- [ ] `.prtool/` and `fixtures/raw/` are created with owner-only permissions; `.prtool/redaction.key` is 0600 and its value is never output.
- [ ] Work item text is not fetched. Eval-only data is never an input to authoring.

**Agent access (CLI-first; replaces "Egress and redaction")**

- [ ] prtool makes no network call except `gh` and the read-only git fallback.
- [ ] The authoring-session example settings are an allowlist (Bash limited to `prtool hunks`, `coverage`, `validate`; strict MCP config; clean working directory; Edit/Write only under `stories/**` with required denies for `prtool.local.json`, `.claude/**`, the skill, `.github/instructions/**` and `.mcp.json`; `Read` denies; no web). A test checks them, bypass probes pass (canary file, absolute-path `gh`, `curl`), and the story path matches no `Read` deny (leak rule, ADR-0002).
- [ ] Copilot is not used for authoring until WI-20 shows an equivalent control.
- [ ] ADR-0002's conditions (a) to (f) hold, with a named owner, before any run on real PRs.
- [ ] `hunks`, `coverage` and `validate` read only the author-visible partition; a planted eval-only canary never appears in their stdout, stderr, exit messages or manifest output, including on error paths.
- [ ] Every experiment result records model and instruction-file version.
- [ ] Redaction (deferred): if it returns, the redaction-spec checklist applies again.

**Evaluation integrity**

- [ ] `PrTooling.Authoring` has no reference to the eval-only loader or types; an architecture test enforces it.
- [ ] Commits whose author **or** committer date is at or after `T` (the first review or inline review comment, bots included), compared as UTC instants, are classified eval-only; Bugbot block stripped.
- [ ] No line-content hash in `PrStory`/`ReviewState` or any export; HunkRefs and fingerprint are content-blind (`h1-`, `f1-`, `dfp1-`).

**Supply chain and CI**

- [ ] SDK pinned in `global.json`; CPM on; lock files committed; locked-mode restore in CI; NuGet Audit on; package source mapping configured.
- [ ] Actions pinned to SHAs; workflow `permissions` minimal; CI uses no secrets and makes no network calls to GitHub APIs or the LLM.

**Output safety (whenever `PrStory` text is rendered, from M1)**

- [ ] Markdown sanitised, raw HTML off, link schemes allowlisted, no remote images, CSP set.
- [ ] Servers bind to loopback only; `AllowedHosts` restricted; no wildcard CORS; state changes need the custom header and launch token.
