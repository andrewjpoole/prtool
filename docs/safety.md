# Safety

PoC guardrails. Short on purpose. Not regulatory guidance.

## Hygiene

- No raw fixtures or snapshots are committed. `fixtures/raw/` and `.prtool/` are gitignored, and CI fails if a tracked file under `fixtures/` is outside `fixtures/synthetic/`. Agents have deny rules on `fixtures/raw`, `.prtool` and `.env*`.
- gitleaks scans this repository's history in CI and in `eng/gitleaks.sh`. It does not scan snapshots; secrets in the benchmark repository are not prtool's concern.
- `prtool fetch` keeps the merge base and head commits in `.prtool/git/` (gitignored), including their author and committer emails. They are never copied into a snapshot. `prtool purge` deletes them.
- Never print or commit credentials. prtool holds none; `gh` keeps its own token.
- Benchmark specifics (repo, PR list) live only in the gitignored `docs/private/`. Tracked content stays generic: no org names, internal hosts, emails or PR numbers.
- Keep PII to the minimum needed, with a legitimate reason for any you hold.

## Review comments and the author

The retro-author is told not to read review comments, review threads or commits made after the PR was opened. This is not a security rule. Those are the ground truth we score against (Exp 2 and 3 especially), so seeing them would make the experiment dishonest.

Enforcement is off for the PoC: the session is a normal one with `gh` available. Record in each Exp 1 result that the agent had `gh` access, so the possible leak is known. Technical enforcement comes back only if we reach Exp 2 scoring. The story is written to the `stories/` folder (`prtool story path`).

## Context files (an accepted exception to the repository allowlist)

`gh` is read-only and limited to the allowlisted repositories (T-CR-3), with one exception decided by the person responsible for this experiment (2026-12-27): `prtool files fetch` may read a file from ANY repository the signed-in `gh` user can access, so a rabbit-hole trail can follow code into other repositories. The exception covers exactly two `gh api` GET shapes (`GhContextRead`: a file at a pinned commit, and a repository's default-branch head). Every other `gh` call keeps the allowlist. The limits stay: validated paths, 1 MB per file, text only, 200 files and 20 MB per snapshot, cached locally with a SHA-256 index. Fetched code is private source that may reach the model through the author agent, like the PR's own code. `prtool serve` never calls `gh`.

## Redaction

Dropped for the PoC, and the library is removed. If needed later it would be rebuilt as a filter inside `prtool fetch`. The earlier threat model, ADRs and redaction spec are in git history, for example `git log --diff-filter=D -- docs/security/threat-model.md`.
