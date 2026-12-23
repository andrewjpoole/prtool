# ADR-0002: prtool is CLI-first and has no LLM client

- Status: Accepted (user decision, 2026-12-23; written by Gandalf; revised by Bilbo, 2026-12-23, for the review findings: conditions before real-PR runs, the authoring-session allowlist, the story path).
- Amends: ADR-0001 (the `PrTooling.Llm` project, `IChatClient`, gateway configuration, `llm.allowedHosts` and `PrTooling.Scoring.Judge` are removed).
- Not regulatory guidance. Outputs remain review aids (PLAN §8).

## Context

ADR-0001 and the M0 plan had prtool call an LLM itself, through an approved gateway, behind a redactor, a cache, an egress audit and a credential-handling regime. That machinery was most of M0's cost and none of it tested the hypotheses (story grouping, classification, tours, navigation).

The engineer already runs an approved agent (Claude Code or Copilot) in their own session, where the agent can read the PR through `gh` under the engineer's permissions.

## Decision

1. **prtool has no LLM client.** It is a CLI. The engineer's approved agent calls its commands.
2. **The host agent is the retro-author.** It reads PR data through prtool commands and writes a `PrStory` file.
3. **`prtool validate` (with `prtool coverage`) is the agent's feedback loop.** The agent runs them, reads the violations, and fixes the story, until the story is valid and covers the diff.
4. **Commands:** `check`, `fetch`, `hunks --json` (stable hunk ids), `coverage`, `validate`, `story baseline`, `purge`. Retro-author behaviour is an instruction file (a Claude Code skill and Copilot instructions), versioned in the repository.
5. **Redaction is deferred.** The merged redaction code stays. It may return as a filter inside `prtool fetch` (`docs/security/redaction-spec.md`).
6. **Assumption (the user's, not yet confirmed by security or compliance):** if an engineer may view a PR and use `gh`, their approved agent may read it. This is about the engineer's own, separate agent session. It does **not** mean the authoring session has `gh`: prtool does the fetch, and the authoring session has no `gh` (leak rule below). The assumption replaces the egress allowlist, the redactor-before-egress rule and the gateway approvals as the control for model access, but only when the conditions below hold. It is not a data-protection basis on its own.

## Conditions before any run on real PRs

All of these must hold. Until they do, the assumption is unconfirmed and no real-PR run happens (M0-plan WI-21 checks them).

- (a) The agent provider's terms (retention, no training, data residency) cover the benchmark repository's data class. Approval of this repository's source does not cover the benchmark repository.
- (b) The agent runs through the approved gateway or account.
- (c) "The engineer can view it on GitHub" is not a data-protection basis. Commit author names and emails in free text, and customer-adjacent test data, still go to the provider and are subject to UK GDPR minimisation.
- (d) A secret in a diff that is already in GitHub is not the same as a secret copied to a provider. Before authoring, the engineer runs `eng/gitleaks.sh snapshot <dir>` (pinned `gitleaks dir --redact`) over the author-visible partition only, never the eval-only partition. It never prints values (WI-07). No redaction is needed for this check.
- (e) The benchmark is limited to repositories with no real customer data.
- (f) Security or compliance confirms in writing, or a named risk owner accepts the risk in writing. A verbal or unowned decision to proceed does not count.

## Consequences

- **No credentials in prtool.** No `ANTHROPIC_*` variables, no gateway headers, no `.env`.
- **No egress from prtool.** prtool talks only to `gh` and, for truncated diffs, the read-only git fallback.
- **Residual moves to the host agent.** The agent can egress, and prtool cannot stop it (threat model T-AG-2). The controls are the conditions above (the user's assumption is only one of them), the approved-agent rule and the leak rule below.
- **Weaker experiment control.** We do not own the prompt, model, temperature or caching. Every result records the model and the instruction-file version (commit SHA) used, and reruns are compared only like for like. Instability across reruns is a finding, as before.
- **Removed:** the `Llm` project and tests, `llm ping`, the response cache, cost budget and egress audit, `llm.allowedHosts`, and the LLM judge. Retired work items are listed in `docs/M0-plan.md`.
- **Simpler feedback loop.** The validator, which is the contract's enforcement point, is now the main quality control on authoring.

## Leak rule (evaluation integrity)

Review comments, reviews and post-review commits are ground truth for scoring only. Because the host agent has its own file and shell access, the type-level split is not enough. The rule:

> **The authoring session sees only prtool output.** Its only data path to the PR is the author-visible output of `prtool hunks`, `coverage` and `validate`. The engineer runs `prtool fetch` outside it. The authoring session has no `gh`.

A deny list cannot enforce this. `Read` denies do not stop `cat` or `grep` through Bash, and `Bash(gh:*)` is a prefix match that an absolute-path `gh`, `env gh`, `sh -c` or `curl` gets past. A GitHub MCP server, auto-memory and squad context are other paths. So the authoring session is an **allowlist**, in a settings file the engineer applies (Claude Code; Copilot is covered below):

- **Bash:** allow only `prtool hunks`, `prtool coverage` and `prtool validate`. Everything else is not allowed. As belt and braces, also deny `curl`, `wget`, `git`, `gh`, `sh`, `bash`, `zsh` and `env`. The allowlist is the control; the denies only catch mistakes in it.
- **MCP:** a strict MCP configuration with no servers (in particular no GitHub MCP).
- **Working directory:** a clean directory with no squad context, no `CLAUDE.md` of the benchmark repository, and auto-memory off. It holds nothing the agent needs. **One story location:** prtool resolves the stories root as `<canonical solution root>/stories/` with the same canonical checks as `rawRoot` (WI-07), creates it 0700, and prints the absolute story path. `.gitignore` and `prtool purge` cover that directory, and nothing else is a story location. The agent reads and writes stories there by absolute path.
- **Read, Grep and Glob:** the session's directory is not the repository, so relative globs match nothing and the Read tool can reach the real snapshot by absolute path. The denies are therefore **anchored to absolute paths**: `Read(//**/fixtures/raw/**)`, `Read(//**/.prtool/**)`, `Read(//**/.env)`, `Read(//**/.env.*)`, with the same patterns for Grep and Glob. The settings also require `permissions.defaultMode: "dontAsk"`: an allowlist that only prompts on other tools is not a control. These denies, with the Bash allowlist, are the control for file reads; a clean cwd is not. The story path (`<root>/stories/<owner>/<repo>/<n>/story.json`) matches none of these globs.
- **Read, Grep and Glob allows:** on the absolute stories root (`<root>/stories/**`), so the session can read its own story; Edit and Write on an existing file need a prior Read, so without this every fix round fails under `dontAsk`. The denies above still win. The anchor syntax (`//**`) is verified in WI-20 (a4), with concrete absolute paths as the fallback.
- **Edit and Write:** allowed only under the absolute path of the stories root (`<root>/stories/**`). Required denies, not recommendations: `prtool.local.json`, `.claude/**`, the retro-author skill file, `.github/instructions/**` and `.mcp.json`. The agent calls prtool and has Edit/Write, so injected PR text must not be able to change the allowlist, the skill or its own settings.
- **Web:** no `WebFetch` or `WebSearch`.
- **Scoring commands** (`prtool eval`, `prtool score`, anything that reads the eval-only partition) are not on the Bash allowlist. They run in a separate session by the engineer.
- **Copilot is not permitted for the authoring session.** Its built-in GitHub tooling may read PR comments natively, and that is unconfirmed. Copilot becomes permitted only when WI-20 shows an equivalent control.

Tests (M0-plan WI-20): the example settings are checked in CI, and a `LocalOnly` run in a real session uses bypass probes: a canary file in a denied area read with `cat`, with the Read tool by absolute path, and with Grep and Glob; an absolute-path `gh`, `env gh`, `sh -c` and `curl`. Each must fail. Path arguments are probed too (`--story` naming an eval-only canary file; `--snapshot` naming the raw root or the eval-only directory). prtool output for those is paths and error class only, never file content. A canary review comment planted in a synthetic eval-only partition must never appear in the stdout, stderr, exit messages or manifest output of any prtool command the session can run, including on error paths, or in the session transcript. WI-21 records the session settings used.

## Alternatives considered

- **Keep the in-process client, simplify it.** Rejected: it still needs credentials, an allowlist, a redactor and an audit, and it duplicates what the approved agent already is.
- **MCP server instead of a CLI.** Deferred. A CLI works with both agents today and is testable without a protocol layer. An MCP wrapper can be added over the same commands.
