# ADR-0002: prtool is CLI-first and has no LLM client

- Status: Accepted (user decision, 2026-12-23; written by Gandalf).
- Amends: ADR-0001 (the `PrTooling.Llm` project, `IChatClient`, gateway configuration, `llm.allowedHosts` and `PrTooling.Scoring.Judge` are removed).
- Not regulatory guidance. Outputs remain review aids (PLAN §8).

## Context

ADR-0001 and the M0 plan had prtool call an LLM itself, through an approved gateway, behind a redactor, a cache, an egress audit and a credential-handling regime. That machinery was most of M0's cost and none of it tested the hypotheses (story grouping, classification, tours, navigation).

The engineer already runs an approved agent (Claude Code or Copilot) that can read the PR through `gh` under the engineer's own permissions.

## Decision

1. **prtool has no LLM client.** It is a CLI. The engineer's approved agent calls its commands.
2. **The host agent is the retro-author.** It reads PR data through prtool commands and writes a `PrStory` file.
3. **`prtool validate` (with `prtool coverage`) is the agent's feedback loop.** The agent runs them, reads the violations, and fixes the story, until the story is valid and covers the diff.
4. **Commands:** `check`, `fetch`, `hunks --json` (stable hunk ids), `coverage`, `validate`, `story baseline`, `purge`. Retro-author behaviour is an instruction file (a Claude Code skill and Copilot instructions), versioned in the repository.
5. **Redaction is deferred.** The merged redaction code stays. It may return as a filter inside `prtool fetch` (`docs/security/redaction-spec.md`).
6. **Assumption (the user's, not yet confirmed by security or compliance):** if an engineer may view a PR and use `gh`, their approved agent may read it. This replaces the egress allowlist, the redactor-before-egress rule and the gateway approvals as the control for model access. The user will confirm it with their security or compliance team before any run on real PRs.

## Consequences

- **No credentials in prtool.** No `ANTHROPIC_*` variables, no gateway headers, no `.env`.
- **No egress from prtool.** prtool talks only to `gh` and, for truncated diffs, the read-only git fallback.
- **Residual moves to the host agent.** The agent can egress, and prtool cannot stop it (threat model T-AG-2). The controls are the user's assumption above, the approved-agent rule and the leak rule below.
- **Weaker experiment control.** We do not own the prompt, model, temperature or caching. Every result records the model and the instruction-file version (commit SHA) used, and reruns are compared only like for like. Instability across reruns is a finding, as before.
- **Removed:** the `Llm` project and tests, `llm ping`, the response cache, cost budget and egress audit, `llm.allowedHosts`, and the LLM judge. Retired work items are listed in `docs/M0-plan.md`.
- **Simpler feedback loop.** The validator, which is the contract's enforcement point, is now the main quality control on authoring.

## Leak rule (evaluation integrity)

Review comments, reviews and post-review commits are ground truth for scoring only. Because the host agent has its own file and shell access, the type-level split is not enough. The rule:

> **The authoring session sees only prtool output.** It runs in a session whose only data path to the PR is the author-visible output of `prtool fetch`, `hunks` and `coverage`.

Enforced by deny rules in the authoring session's settings (Claude Code `permissions.deny`; the equivalent Copilot configuration):

- no `Read` of `fixtures/raw/**` (the agent reads PR data through prtool, which serves the author-visible partition only) and of `.prtool/**`;
- no `gh` (`Bash(gh:*)`), so the agent cannot fetch review comments itself, and no `git log`, `git show` or `git fetch` against the benchmark repository;
- no `WebFetch` or `WebSearch` for the PR;
- no `Bash(prtool eval:*)`, `Bash(prtool score:*)` or any command that reads the eval-only partition. Those run in a separate session by the engineer.

The M0 checklist item for a leak: a canary review comment planted in a synthetic eval-only partition never appears in any prtool command's output or in the authoring session transcript. WI-21 records the session settings used.

## Alternatives considered

- **Keep the in-process client, simplify it.** Rejected: it still needs credentials, an allowlist, a redactor and an audit, and it duplicates what the approved agent already is.
- **MCP server instead of a CLI.** Deferred. A CLI works with both agents today and is testable without a protocol layer. An MCP wrapper can be added over the same commands.
