# Safety

PoC guardrails. Short on purpose. Not regulatory guidance.

## Repository hygiene

- No raw fixtures or snapshots are committed. `fixtures/raw/` and `.prtool/` are gitignored, and CI fails if a tracked file under `fixtures/` is outside `fixtures/synthetic/`.
- gitleaks stays in CI and in `eng/gitleaks.sh`.
- Benchmark specifics (repo, PR list) live only in the gitignored `docs/private/`. Tracked content stays generic: no org names, internal hosts, emails or PR numbers.
- No secrets in code, config or logs. prtool holds no credentials; `gh` keeps its own token.
- Keep PII to the minimum needed, and have a legitimate reason for any you hold.

## Keeping evaluation data from the author

Review comments, reviews and post-review commits are for scoring only. If the authoring agent sees them the experiment is void.

- The authoring session only sees prtool output (`hunks`, `coverage`, `validate`). The engineer runs `prtool fetch` outside it, and the session has no `gh`, no GitHub MCP server, and no web tools.
- Deny rules alone do not hold: `cat` through Bash bypasses a `Read` deny. So the session is an allowlist: Bash limited to those three prtool commands, no MCP servers, a clean working directory, auto-memory off.
- Edit and Write only under `stories/`, which sits outside every denied path. The session must not be able to edit its own settings, instruction file or config.
- Scoring runs in a separate session run by the engineer.
- Copilot is not used for authoring until it shows an equivalent control. Its built-in GitHub tooling may read PR comments.
- Every result records the model and the instruction-file commit. Compare reruns like for like.

## Before any run on real PRs

All of these, no exceptions. The user's working assumption (if an engineer can see the PR and use `gh`, their approved agent may read it) is not yet confirmed by security or compliance.

- Security or compliance confirms in writing, or a named risk owner accepts the risk in writing. A verbal or unowned yes does not count.
- The agent provider's terms (retention, no training, residency) cover the benchmark repo's data class.
- The agent runs through the approved gateway or account.
- "The engineer can see it on GitHub" is not a data-protection basis. Author names, emails in free text and customer-adjacent test data still go to the provider. UK GDPR minimisation applies.
- A secret already in GitHub is not the same as a secret copied to a provider. Run `eng/gitleaks.sh` over the author-visible data before authoring.
- Benchmark only repos with no real customer data.

## Redaction

Deferred. The merged redaction library is unused. If needed it may return as a filter inside `prtool fetch`. The spec is `docs/security/redaction-spec.md` (kept for now because tests read it; the earlier threat model and ADRs are in git history before this commit, for example `git log --diff-filter=D -- docs/security/threat-model.md`).
