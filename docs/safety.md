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

## Before any run on real PRs

Written confirmation from security or compliance, or a named risk owner accepting the risk in writing. A verbal or unowned yes does not count. Also: the provider's terms cover the benchmark repo's data class, the agent uses the approved gateway or account, and the repo has no real customer data.

## Redaction

Dropped for the PoC, and the library is removed. If needed later it would be rebuilt as a filter inside `prtool fetch`. The earlier threat model, ADRs and redaction spec are in git history, for example `git log --diff-filter=D -- docs/security/threat-model.md`.
