# Prompts

`retro-author.md` is the instruction file for Exp 1 (story grouping). It is plain markdown with no tool-specific syntax.
**Claude Code skill:** copy it to `SKILL.md` in a skill folder you control, for example `~/.claude/skills/retro-author/`. The squad does not edit `.claude/`.
**Copilot:** can be tried with the same file as custom instructions.
Run it as a normal session. Record the model, the instruction-file commit, and that the agent had `gh` access (see `docs/safety.md`).

`story-editor.md` is the instruction file for changing an existing story's groups on a reviewer's request (merge, split, move, rename, reorder, reclassify). It runs `prtool story edit` and never edits story JSON by hand. Same setup as above.

`rabbit-hole-author.md` is the instruction file for adding rabbit holes (guided trails with a way back up) to an existing story. It runs `prtool files` and `prtool rabbit-hole add` and never edits story JSON by hand. Same setup as above.
