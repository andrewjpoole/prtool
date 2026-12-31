# Experiment log

One entry per run. Keep it short.  Record failures and surprises. Retro-authored results understate what a real authoring agent could do, so say so.

| Experiment | Date | Input | Result | Decision |
|---|---|---|---|---|
| Exp N: name | YYYY-MM-DD | PR (private id), model, instruction-file commit | metrics and what we saw | adopt / iterate / drop |
| Exp 1: story grouping | 2026-12-25 | One public PR (`andrewjpoole/prtool#7`) and private PRs from the benchmark repo (ids in `docs/private/`); retro-author prompt 0.2.0 to 0.4.1, Claude Sonnet 5.5; real runs of the viewer on the private ones | 100% hunk coverage enforced by `prtool validate` and `prtool coverage` (every story that was accepted is fully covered, no double cover). Grouped view preferred by the human reviewer on the PRs tried; judged by the reviewer as "looks very promising, the first experiment passes". The 4-of-6 preference count and the median coherence score were not tabulated; this is a single reviewer's judgement on fewer than 6 PRs. Retro-authored stories use the merged diff and understate what an authoring agent could do. 0.3.1 told the agent tags were free text (they are an enum); found by the 0.4.0 dry run, fixed in 0.4.1. | **Adopt** the grouped view, with classes (`trivial`/`supporting`/`significant`) and the viewer. Repeat the scored comparison on more PRs when there is a second reviewer. |
| Exp 2: change classification | — | About 100 hand-labelled hunks plus review comments as ground truth | Not started | Plan first, see the link below |

Plans: [Exp 2, change classification](exp2-classification.md) (draft), next up.

## Reading the table

- *Input* names the PR or PRs used.
- *Result* carries numbers where we have them.
- *Decision* is one of **adopt**, **iterate** or **drop**.

To review a fetched PR in the viewer:

```bash
prtool serve
```

