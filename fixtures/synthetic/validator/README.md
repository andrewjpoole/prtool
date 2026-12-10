# Validator invariant cases (WI-10)

Data-driven cases for the PrStory and ReviewState validator (`docs/schema/README.md` §9, M0-plan WI-10).
Every case is synthetic: hand-built from the schema README example or from small invented diffs.
Owners, repositories and SHAs are placeholders (`example-org`, `example-repo`, repeated-digit SHAs).

## Layout

One directory per case: `fixtures/synthetic/validator/<case-name>/`.

| File | Required | Meaning |
|---|---|---|
| `story.json` | one of the two | PrStory under test. |
| `reviewstate.json` | one of the two | ReviewState under test. |
| `diff.patch` | yes for a story, optional for a ReviewState | Raw diff bytes (stored byte-for-byte, `.gitattributes`). |
| `expected.json` | yes | `{ "violations": [ { "code": "INV-COV-2", "pointer": "/changes/1" } ] }`. `pointer` is optional. `[]` means the document is valid. |
| `case.json` | yes | `{ "description": "...", "exercises": ["INV-COV-5"] }`. `exercises` lists the codes a **positive** case is meant to prove are not falsely reported; it is required when `violations` is empty. |
| `snapshot.json` | optional | `{ "prRef": { ... } }`: the snapshot manifest `prRef` (input for INV-DIFF-3). Absent = bare diff input, INV-DIFF-3 not checked. |
| `files/<side>/<path>` | optional | File-content lookup `(side, path) -> bytes` for INV-ANC-2 / INV-RS-3 line counts. A file not present here means "content unknown" (lookup returns null). |

`case.json`, `snapshot.json` and `files/` extend the README §9 layout; see the decision recorded by Samwise on 2026-12-10.

## Matching rule

A case passes when:

1. the set of distinct codes the validator reports equals the set of codes in `expected.json`, and
2. every expected entry that has a `pointer` is matched by a reported violation with that code and pointer.

The number of violations per code is not compared (schema libraries differ in how many errors one mistake produces, and a cycle or an uncovered range may be reported once per node). `tests/PrTooling.Core.Tests/Validator/ViolationMatcher.cs` implements this rule.

## Conventions the cases assume

These resolve points the schema README leaves open. They are recorded as a team decision and reported to the schema owner; if the README is changed, change the cases with it.

- **No cascades.** A rule whose input is unresolved is not evaluated for that node: a change with an unknown `hunkRef` gets INV-COV-4 only (no INV-COV-3, INV-KIND-*, INV-ANC-3 for it). A self-parent group gets INV-GRP-2 only (INV-GRP-3 is for cycles of two or more groups). A dangling `parentId` is INV-GRP-2 only.
- **Unparseable diff.** When the diff fails INV-DIFF-2, INV-DIFF-1 is not reported (there is no fingerprint to compare).
- **Stages.** Cases that fail INV-SCHEMA or INV-VER-1 have a correct fingerprint and parseable diff, so they do not depend on whether stages 1 to 3 short-circuit each other.
- **Umbrella codes.** INV-LNK-4 and INV-TOUR-1 restate INV-ANC-1 and INV-ANC-2 for comment and tour-step anchors. Both the base code and the umbrella code are reported. A `pr://` link that resolves to a path not in the diff gets INV-LNK-1 and INV-ANC-2 (INV-ANC-2's scope names `pr://` links); an inverted `pr://` range gets INV-LNK-1 only (INV-ANC-1's scope is anchors in the document). A change anchor gets INV-ANC-1 or INV-ANC-3, never INV-ANC-2 (INV-ANC-2 does not list changes).

## Codes without a negative case

- **INV-RS-4** (a ReviewState applies only to `prRef.headSha`) is a consumer rule. The validator contract (§9) gives ReviewState validation no head SHA to compare against, so no document can violate it. `ValidatorCorpusTests` lists it as exempt with this reason.
