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

### 2026-12-10: WI-15 sign-off for WI-R1 (redaction engine): BLOCK (B1-B4)
- Tests and gitleaks were green, but adversarial probes run in an isolated `git archive` copy found 4 fail-open paths: PEM BEGIN line with escaped `\n` but no END (C# string concatenation) leaked the key body; a partial .pem diff with no visible BEGIN was not excluded; placeholder-shaped strings hid secrets (open category grammar, spans that partly overlap a placeholder dropped); any `\`-prefixed or `index`-prefixed diff line passed unscanned.
- Learned: an "existing placeholders are allowlisted" rule for idempotence is a bypass unless (a) the placeholder grammar is closed (known categories only, since secrets like AWS key ids and digit-only PII fit `[A-Z0-9_]+`) and (b) only spans wholly inside a placeholder are dropped. Test it with a secret inside the category field and a secret next to a placeholder in a permissive-charset group (URL password).
- Learned: an "inline vs multi-line" split for PEM keys must choose inline only when END is on the same line. The common concatenated-string form has `\n` on every line and no END on the BEGIN line.
- Learned: when classification depends on content that may be absent (a .pem diff that only touches body lines), the diff path must default to excluded and require an affirmative clear, the same as the classifier with null content. Check that every entry point applies the same fail-closed default.
- Learned: role classification by prefix (diff markers, structured headers) is fail-open for unknown input. Require the exact or structural shape, otherwise scan.


### 2026-12-10: WI-15 sign-off for WI-05 (gh wrapper + config loader): BLOCK (B1)
- Gates green and the gh argument grammar held under 48 adversarial lists. One gap: the fixtures/.prtool path denylist compared strings case-insensitively, but APFS also folds U+FB01 (fi ligature) and U+017F (long s), so a differently spelled path opened the real fixtures/ directory and loaded a planted config. A directory link whose target used the folded spelling worked as well.
- Learned: "case-insensitive compare" is not the filesystem's name equivalence. APFS uses Unicode case folding, and NTFS adds 8.3 short names. A path denylist must run on the canonical path taken from the opened handle (macOS F_GETPATH, Linux /proc/self/fd, Windows GetFinalPathNameByHandle), not on the spelling the caller gave. The same path should be printed for tamper visibility. Test with ligature and long-s spellings.
- Learned: before trusting the result of a quick probe harness, write its output to a file and compare repeated runs. Output filters in the shell can shift lines and fake an "ALLOWED" result.
- Learned: check whether a CLI wrapper's child runs VCS commands in an inherited current directory. Put a fake git on PATH and a core.fsmonitor trap in the directory. Even when the check is clean, set the child's working directory to a fixed one.

### 2026-12-10: WI-05 re-review: SIGN-OFF (B1 cleared; merge condition M1: x64 Linux CI after push)
- The real-path check runs on the open handle and cleared every folded spelling and folded-link route end to end. Refusal messages printing the on-disk spelling are a cheap way to prove which check fired.
- Learned: to check a variadic P/Invoke workaround, call it with deliberately wrong padding in a throwaway process. A wrong slot either crashes or makes the kernel write to some other address and return success. So a fresh zeroed buffer plus "empty means refuse" is what keeps it fail-closed. A non-variadic API (for example fgetattrlist) avoids the issue entirely.
- Learned: reading the path from a handle gives the name at the moment of reading, not at open. Rename and delete races, and hard links, still apply. For a hard guarantee, compare the handle's dev/ino with a stat of the returned path, and reject Linux's " (deleted)" suffix.
- Learned: code paths for an OS or architecture that has no CI leg have never run. State that as a residual or a merge condition, never as "covered".

### 2026-12-10: WI-R1 re-review (e12ffdd): SIGN-OFF (B1-B4 cleared)
- I re-ran the original probes and added new ones aimed at the fixes: abusing the clear-list, case and Unicode path variants, crafted placeholders, BEGIN variants, and marker and header look-alikes. Every B-class probe is now redacted. The leaks that remain are spec residuals or deliberate obfuscation, recorded as A8-A13. I amended spec §2, §3.1, §3.7 and §3.8. The policy version stays 1.0.0 because nothing has shipped yet.
- Learned: run the gates in a real clone (`git clone --no-hardlinks` and a checkout), not a `git archive` copy. Version and source-revision tests need `.git`, and an archive copy fails them for reasons that have nothing to do with the code. Keep isolated archive copies for probes only.
- Learned: when a leak probe passes in a diff, check whether the role classification was correct or whether the detector simply missed the value. A digit right before a token beats the detector's left boundary, and that looks the same as an unscanned header. Re-run the same value in a plain file to tell them apart.
- Learned: a scanner that works hunk by hunk loses multi-line context in two ways. The `@@` function context can hold the opening line, and a hunk can show only body lines. An affirmative clear-list fixes this for files classified by extension. For any other file it needs a content heuristic, such as runs of base64 lines. Spec it as a stated residual rather than leaving it implicit.
- Learned: a clear-list exposed as a public settable set is a trust claim that any caller can make. Prefer an opaque token that only the classifier can mint, given the content. Otherwise, copy the set into an ordinal set inside the redactor so a case-insensitive set from the caller cannot widen the clear.
### 2026-12-10: WI-14 delivered: snapshot field allowlist (a) and known-public emulator hashes (b)
- (a) docs/security/snapshot-field-allowlist.md: default-deny projection for the 7 WI-06 JSON files, `gh api` GET endpoints only, no wildcards, user objects reduced to login/type, emails in author-visible text and in commit messages replaced (rule 5; redaction-spec E1 amended to match). Open items F-1 (no GET source for a body-edit time, so `bodyEditedAfterReview` is unknown under the read-only wrapper) and F-2 (the pull commits endpoint caps at 250 commits, so fail closed).
- (b) src/PrTooling.Redaction/KnownPublicValueHashes.cs: 4 SHA-256 hashes with Microsoft Learn citations. WI-R1 plugs it in with one line: `DefaultSha256 = KnownPublicValueHashes.Sha256`.
- Learned: `commit.verification.payload` in the GitHub commit API is the raw commit object, so it carries author and committer emails. A "drop author/committer email" rule that deletes fields misses it. Build output objects from an allowlist and never strip a response. `Co-authored-by:`/`Signed-off-by:` trailers put emails into the message text itself.
- Learned: hash well-known keys straight from the vendor page (curl, regex, shasum), not through a summarising fetch tool, and cross-check against an independent recollection. The 88-character keys can't be rebuilt in a test without committing them in a recoverable form, so the test proves only the non-key values and the well-formedness. The key hashes need an independent reviewer to recompute them.
- Learned: the local `dotnet` shell wrapper can hide build errors behind a summary line. Use `command dotnet` for gate runs.
