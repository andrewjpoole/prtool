# Gandalf — History

## Core Context

- **Role:** Lead / Architect
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

### 2026-12-09: M0 architecture, PrStory v1 contract, M0 plan
- Wrote ADR-0001, docs/schema/{prstory,reviewstate}.v1.schema.json + README invariants (INV-* codes) + examples, docs/M0-plan.md (WI-01..17, WI-R1..R3, WI-07s).
- Learned: never put an unsalted content hash (HunkRef, diff hash) in a shareable artefact; a diff can hold secrets. Positional refs + shape fingerprint + base/head SHAs bind just as well. Read the security spec before fixing identity schemes.
- Learned: validate schemas and examples with an independent script (python jsonschema in scratchpad venv) and compute reference vectors there; it caught a bare-link punctuation bug in my own example.
- Learned: line-preservation is a cross-cutting invariant (redaction, excluded files, anchors). Any replacement of diff content must keep prefix chars and line counts.
- Gimli carries most of M0; Legolas is idle until M1 and is the natural offload for WI-03 if routing allows.

### 2026-12-09: Retro on Elrond's REJECT of the M0 design set
- Most of the 10 required changes came from stale text (user answers landed in the inbox mid-draft) or cross-doc drift (one-way reconciliation, then I amended WI-06 after Faramir's pass). The content itself passed review.
- Learned: after the last amendment from any author, re-read decisions/inbox and do one consistency pass across all the docs touched before hand-back. Map every mitigation and test to a work item.
- Actions: A1 freshness gate (coordinator), A2 cross-artefact consistency pass (lead author), A3 traceability mapping (Faramir / WI author, enforced by Elrond). Recorded in decisions/inbox/gandalf-retro-m0-design-set-reject-*.md.
- Still to do: R4 asks me to record the WI-06 ">=" amendment via squad_decide.

### 2026-12-10: Revised WI-00 public hygiene after a security BLOCK and a review REJECT
- Learned: when a control's values move from reviewed code into a local file, that file becomes a trust anchor. Threat-model it at the same time (tampering, planting) and define how it is located without depending on the current directory or the repository being processed.
- Learned: keep template placeholders and synthetic test values distinct. If the loader rejects placeholders, a test that uses them as "valid" can never pass.
- Learned: a new consumer of a loader adds a dependency edge. Update "Depends on", the lane note and the graph together.
- Learned: in decision records, attribute only the user's own words to the user. Label coordinator working rules as such in a dated Provenance line, not in the middle of Why.
- Applied the retro A2 consistency pass (file name, keys, placeholder and test values, exit code, location rule) across PLAN, M0-plan, ADR, threat model and the template before hand-back.

### 2026-12-10: Schema README §9 rulings for the WI-10 corpus (branch m0/schema-clarifications, 2525eac)
- Learned: a contract that lists rules without saying which codes one fault produces leaves test authors to invent conventions. Every rule that restates another (umbrella codes) or consumes another's output (cascades) needs a stated reporting rule, and the stage order must be checked for unreachable branches (VER-1 MAJOR != 1 was dead behind the schemaVersion pattern; fixed by running VER-1 first).
- Learned: scope lists ("comments, tour steps, pr:// links") inside a rule silently create asymmetries. Decide by node type: links are not anchors, so link failures are INV-LNK-1 only.
- Applied: one corpus case changes (lnk-1-side-base-link-to-added-file drops INV-ANC-2). No schemaVersion change. Also aligned PLAN.md with T-CR-1 (prtool never reads the gh token).

### 2026-12-10: W3-R3 revision on WI-03 (7f83314) and schema rulings for WI-04
- Fixed PrLink: reject an empty last segment in parse (DecodePath) and in the constructor (so Format never emits one); RepoPath unchanged. 490 tests, 475 passed, 15 skipped. Mutations: parse check off -> 5 fail; ctor check off -> 2 fail.
- Learned: `if (false)` as a mutation fails the -warnaserror build (CS0162 unreachable code) and looks like "0 failed". Mutate to a non-constant condition, and treat any build failure in a mutation run as invalid, never as a survivor.
- Learned: when a parser builds its result through a validating constructor, removing the parser's own check can surface as an exception escaping TryParse rather than a false return. Keep the explicit parse check so TryParse never throws.
- Ruled (decision 89a80e4e): $defs/path rejects a trailing '/' (correction to 1.0, pattern contradicted its description); duplicate member names are INV-SCHEMA, and a duplicated root schemaVersion is silent in stage 1. README change goes on m0/schema-clarifications; code goes in WI-04.
### 2026-12-10: Plan and schema follow-ups on one branch (m0/plan-schema-followups)
- Carried ruling 89a80e4e (trailing '/' rejected by `$defs/path`; duplicate members are INV-SCHEMA, stage 1 silent) into the schema and README, and routed review advisories (W14-R1 rule 5, F-1, F-2, WI-06 (d) vs E1, WI-04 consolidation, WI-R2 category and known-public reachability) into exactly one work item each.
- Learned: when a ruling lands after the branches it affects were approved, put the follow-ups on one new branch cut from the approved tip. The approved branches merge unchanged and the re-review covers only the delta.
- Learned: check an advisory's claimed semantics against the spec before writing acceptance. My first draft said known-public values are "suppressed"; spec case 28 says they are kept and recorded as INFO KNOWN_PUBLIC.
- Learned: `$defs/path` lives only in the PrStory schema; ReviewState refers to it by `$id`, so one pattern edit covers both. Re-ran the independent jsonschema check: both examples still validate, and the pattern vectors (a/, a/b/, /, a//b, ./a) behave as ruled.
