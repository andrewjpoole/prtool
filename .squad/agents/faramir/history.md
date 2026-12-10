# Faramir — History

## Core Context

- **Role:** Security Engineer
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

### 2026-12-09: M0 threat model, redaction spec, .gitignore hardening
- Wrote docs/security/threat-model.md (STRIDE across credentials, diff secrets, PII, egress, prompt injection, eval leak, debugger capture, viewer, supply chain, coding-agent side channel; M0 checklist for Elrond) and docs/security/redaction-spec.md (detectors, `[[REDACTED:CAT:hmac8]]` placeholder, enforcement points E1-E8, 40 test cases). Appended a security section to .gitignore with fixtures/ default-deny.
- Learned: SHA-512 base64 lockfile hashes (`contentHash`, `sha512-`) have exactly the 88-char `==` shape of Azure storage keys, so a lockfile exclusion is needed. Generic keyword rules hit identifier references (`configuration[...]`) unless unquoted identifiers are skipped. Keep known-public emulator keys as SHA-256 hashes in source so our own repo doesn't trip secret scanners. Test fakes must be generated at runtime and must not be repeated-char, because the placeholder allowlist would swallow them.
- Learned: post-review fixup commits and edited PR bodies are an eval-data leak path even inside the "author-visible" set; the final merged diff inherently contains review-driven fixes (methodological residual, must be stated in write-ups).
- Learned: coding agents (Claude Code/Copilot) reading fixtures/raw are an egress channel outside the LiteLLM redactor. Recommend deny-read rules (open item O-2).
- Open items for the user: O-1 PR body/commits within the source-code approval; O-2 agent provider path; O-3 Exp 6 trace narration approval; O-4 LLM-as-judge over review comments.

### 2026-12-09: Reconciled security docs with Gandalf's M0 architecture
- Agreed all four of Gandalf's decisions (line-preserving excluded-file diff, content-blind h1-/f1-/dfp1- refs, PrTooling.Redaction assembly, author-OR-committer-date eval-only rule) and updated redaction-spec §1.4, §1.6, §2, §3.8, §4, §7, §8 (29, 40) and threat-model (T-SD-1, T-SD-4, new T-SD-6, T-EV-2, checklist) to match.
- Learned: git's hunk-header function context is filled from the nearest preceding line starting with a letter/_/$, which in a key file is a key line. "Headers unchanged" for excluded files leaks key material; the context must be replaced. Open with Gandalf (WI-06 wording).
- Learned: a type-level trust boundary needs construction rules: sealed class not record (`with` copies) or struct (`default`), no deserialisation, InternalsVisibleTo only the test project.
- Learned: content-blind fingerprints do not bind content; callers must check story prRef == manifest prRef.


### 2026-12-09: WI-15 sign-off for WI-01 (scaffold and CI): SIGN-OFF, gitleaks allowlist approved
- Signed off commits 1e028c0 and c316df2 with no required changes; there are 6 advisories (A1-A6). Approved the private-key allowlist for the three secret-handling SKILL.md copies after adversarial tests with gitleaks 8.30.1 and generated RSA, EC and OpenSSH keys. Every real key was still reported: multi-line, single-line, inline in the table row, at the allowlisted paths, and at near-miss paths. Confirmed the OTLP loopback-only policy. Independently re-verified the gitleaks checksums and the action tag SHAs.
- Learned: a gitleaks allowlist scoped with `regexTarget = "match"`, an anchored regex whose character class excludes lowercase letters, digits and newlines, `condition = AND` with exact paths, and `targetRules` cannot suppress PEM key material, because a PEM body always has newlines and base64 has lowercase letters and digits. The test is to show the entry does the suppressing (1 finding with the default config, 0 with ours), then plant real keys next to and inside the allowlisted text.
- Learned: a reflection-based "no raw-text public member" test that uses DeclaredOnly and checks only parameters misses inherited members, such as a type deriving from DelegatingChatClient, and members that return raw-text-accepting clients. Raised for WI-08 (A3).


### 2026-12-10: WI-00 public-hygiene sign-off: BLOCK (F1, F2)
- Leak sweep clean: git ls-files plus untracked files that are not ignored, checked against terms from docs/private/benchmark.md, PR-number forms, hostname extraction and usernames. Removals are fully preserved privately. Two BLOCKs. F1: the local allowlist config file is a new trust anchor and has no tampering threat. F2: "repository root" is undefined, so an untrusted benchmark checkout could supply its own config.
- Learned: moving an allowlist from code to a local file is not "only the source changes". It moves the trust anchor from reviewed code to something any local process can write. Threat-model the file, pin how it is located without using the current directory, and show the values in effect on each egress command.
- Learned: a fresh public history must also clean commit metadata. The local author and committer email and the signing key UID carried the work domain. Sweep the metadata as well as the tree, and push only with explicit refspecs.
- Learned: a leak denylist cannot be committed to a public repo, because hashes of short words can be brute-forced. Keep it in a local hook reading an ignored file, plus push-protection patterns set in the host's settings.
### 2026-12-10: WI-00 re-review: SIGN-OFF (F1, F2 cleared)
- Accepted the config location rule: an explicit flag, else walk up from the running assembly's directory to a solution marker, else fail closed. It never uses the current directory, a VCS toplevel or an environment variable. Leak sweep clean. 6 advisories. Push conditions P1-P6 still stand, and the commit email has not yet changed.
- Learned: when a trust-anchor file is located by walking up from the binary, check where the build output goes, such as in-tree bin or an artifacts path. Then confirm the walk can only ascend, so an untrusted tree further down cannot win. An out-of-tree output should fail closed, not search wider.
- Learned: a file-mode check on its own is incomplete. A writable parent directory allows replacement by rename. Checks and hashing must use one open handle, otherwise the audited hash may not match the parsed bytes. Path-component denylists must match case-insensitively on case-insensitive filesystems, and treat Windows reparse points as links.

### 2026-12-10: WI-14 delivered: snapshot field allowlist (a) and known-public emulator hashes (b)
- (a) docs/security/snapshot-field-allowlist.md: default-deny projection for the 7 WI-06 JSON files, `gh api` GET endpoints only, no wildcards, user objects reduced to login/type, emails in author-visible text and in commit messages replaced (rule 5; redaction-spec E1 amended to match). Open items F-1 (no GET source for a body-edit time, so `bodyEditedAfterReview` is unknown under the read-only wrapper) and F-2 (the pull commits endpoint caps at 250 commits, so fail closed).
- (b) src/PrTooling.Redaction/KnownPublicValueHashes.cs: 4 SHA-256 hashes with Microsoft Learn citations. WI-R1 plugs it in with one line: `DefaultSha256 = KnownPublicValueHashes.Sha256`.
- Learned: `commit.verification.payload` in the GitHub commit API is the raw commit object, so it carries author and committer emails. A "drop author/committer email" rule that deletes fields misses it. Build output objects from an allowlist and never strip a response. `Co-authored-by:`/`Signed-off-by:` trailers put emails into the message text itself.
- Learned: hash well-known keys straight from the vendor page (curl, regex, shasum), not through a summarising fetch tool, and cross-check against an independent recollection. The 88-character keys can't be rebuilt in a test without committing them in a recoverable form, so the test proves only the non-key values and the well-formedness. The key hashes need an independent reviewer to recompute them.
- Learned: the local `dotnet` shell wrapper can hide build errors behind a summary line. Use `command dotnet` for gate runs.
