# Prompts

`retro-author.md` is the instruction file for Exp 1 (story grouping). It is plain markdown with no tool-specific syntax.
**Claude Code skill:** copy it to `SKILL.md` in a skill folder you control, for example `~/.claude/skills/retro-author/`. The squad does not edit `.claude/`.
**Copilot:** paste or point to it as custom instructions, but only once Copilot shows controls equivalent to the ones below (`docs/safety.md`).
**Session settings** (from `docs/safety.md`): Bash allowlisted to `prtool hunks`, `coverage` and `validate` (plus `story path`); no MCP servers, no `gh`, no web tools; clean working directory; auto-memory off; Edit and Write only under `stories/`; the session cannot edit its own settings or instruction file.
Run `prtool fetch` outside the session, score in a separate session, and record the model and the instruction-file commit with each result.
