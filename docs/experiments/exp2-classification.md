# Exp 2: change classification

Status: draft plan. Time-box: about three working days after the viewer polish lands. Not started.

## Question

Can we label each change `significant`, `supporting` or `trivial` reliably enough that a reviewer can clear the trivial ones first without missing anything that matters?

The cost is asymmetric. A significant change labelled trivial is a missed review. A trivial change labelled significant is a few wasted seconds. So the headline number is significant recall, and collapse is only worth counting when recall holds.

## Success criteria (from `docs/PLAN.md`, made measurable)

1. **Significant recall of at least 95%**, hunk-weighted, on the held-out PRs, against the ground truth below. Also reported line-weighted. Both must clear 95%, and every miss is listed and explained.
2. **At least 60% of changed lines safely collapsed** (labelled trivial, and not ground-truth significant) on the noisy PRs. A PR is *noisy* if at least half its changed lines are lockfiles, generated code, formatting, renames or moves, docs or tests. Decide the noisy list from file paths before any scoring.

Fail on criterion 1 means the classes cannot be trusted for "clear these first". Fail on criterion 2 only means the feature saves less time than hoped.

## Systems under test

| System | What it is |
|---|---|
| S0 baseline | Everything significant. Recall 100%, collapse 0%. The floor. |
| S1 path baseline | Class from file path only: lockfile, generated, docs trivial; tests supporting; the rest significant. The cheap alternative to beat. |
| S2 rules | `prtool classify`: deterministic rules over the author-visible diff only. Outputs a class and the rule that fired. Anything no rule is certain about is "unknown", which counts as significant. |
| S3 agent | The `class` the retro-author prompt (0.4.x) writes today. |
| S4 hybrid | S2's certain-trivial and certain-supporting verdicts win; the agent decides the unknowns; on disagreement the higher class wins. |

Rules for S2, in order, each with unit tests on synthetic diffs: whitespace-only; line-ending only; import and `using` reordering only; pure rename or move with identical content (similarity 100%); lockfile and generated paths (patterns recorded in the repo, checked against `.gitattributes` `linguist-generated` if present); version bump in a manifest; comment-only change; docs-only (`*.md`, `docs/`); test-only paths as supporting. A hunk that mixes a trivial edit with anything else is significant. No rule may read the evaluation-only partition.

## Ground truth

Three signals, strongest first, none visible to the authoring agent or to S2:

1. **Hand labels.** About 200 hunks, stratified across the PRs and across what S1 to S4 predict (so disagreements are over-sampled), labelled by one human reviewer using the viewer with classes hidden. A second labeller on 30 hunks gives an agreement figure. These decide any conflict between signals.
2. **Review comments.** A hunk that drew a substantive review comment (anchored inside it, on its side) counts as significant. Comments are filtered first: bots, "nit:", "LGTM", emoji-only and replies in a thread by the PR author do not count. Comments that cannot be mapped to a hunk (outdated anchors) are dropped and counted.
3. **Post-review commits.** A hunk whose lines were changed by a commit after the first review counts as significant: the review caused a change.

A hunk is ground-truth significant if hand-labelled significant, or (when unlabelled) if signal 2 or 3 fires. Unlabelled hunks with no signal are *unknown*, and are excluded from recall and counted separately, so the recall figure is never inflated by assuming silence means trivial. The comment and post-review signals are proxies. The labelled sample measures how far they can be trusted: report their recall and precision against the hand labels before using them for anything.

## Data and leakage controls

- Development and held-out split by PR, fixed before work starts, roughly half each. Rules and prompt variants are tuned on the dev set only. Report held-out numbers once per system.
- The ground-truth extractor and the scorer are the only code that reads the evaluation-only partition. They run locally, write to the gitignored `docs/private/`, and never feed anything back to an authoring run. An architecture test already stops the author-side code from referencing the evaluation reader; extend it to cover `prtool classify`.
- Tracked docs get aggregate numbers only: counts and percentages per system, no repo name, PR numbers, titles, paths or comment text.

## Work items

1. `prtool eval truth`: maps review comments and post-review commits onto hunk ids, applies the comment filter, writes a truth file (hunk id, signals, counts) under `docs/private/`. Reports unmappable comments.
2. `prtool classify`: the S2 rules, `--json`, one rule id per verdict. Unit tests per rule, including the mixed-hunk case.
3. Labelling sheet: a sampler that picks the stratified 200 and a way to record labels (a local file; optionally a viewer mode that hides classes).
4. `prtool eval classify`: scores any story or classifier output against the truth: confusion matrix, hunk and line recall of significant, collapse percentage, the list of unsafe collapses with path and size (no code).
5. Runs: S3 (and a prompt variant, if the first run shows a pattern) on the held-out PRs; S4 computed from S2 and S3.
6. Write-up in `docs/experiments/README.md`: the numbers, every unsafe collapse, a decision.

## Decisions this makes

- **Adopt** S2 as a deterministic pre-pass in `prtool` and let the viewer default to "trivial first" if S2 or S4 clears criterion 1.
- **Adopt the agent's class only with a human check** if only S3 or S4 clear it narrowly: the viewer shows the class with its reason, and "mark trivial reviewed" confirms how many hunks it covers first.
- **Drop automatic collapse** if nothing clears criterion 1. Keep classes as hints, not as a way to skip.

## Risks

- **Small N.** About 200 labels over a handful of PRs gives wide intervals; report them. One unsafe collapse in a small sample matters.
- **Comment proxy noise.** Reviewers comment on style and skip real defects. That is why hand labels decide and why the proxy is validated before use.
- **Single labeller bias.** Mitigated only partly by the 30-hunk second pass.
- **Retro-authoring understates a real author.** The agent sees the merged diff, not the working process, so S3 is a lower bound.
- **Model drift.** Record model and prompt version per run; a new model needs a new run.
