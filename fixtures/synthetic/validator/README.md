# Validator invariant cases (WI-10)

Data-driven cases for the PrStory and ReviewState validator (`docs/schema/README.md` §9, M0-plan WI-10).
Every case is synthetic: hand-built from the schema README example or from small invented diffs.
Owners, repositories and SHAs are placeholders (`example-org`, `example-repo`, repeated-digit SHAs).

## Layout and matching

The case layout (`story.json` or `reviewstate.json`, `diff.patch`, `expected.json`, `case.json`, optional `snapshot.json` and `files/<side>/<path>`) and the set-based matching rule are defined in schema README §9.5. In short: a case passes when the set of distinct codes reported equals the set in `expected.json`, and every expected entry with a `pointer` is matched by a reported violation with that code and pointer. The number of violations per code is not compared. `tests/PrTooling.Core.Tests/Validator/ViolationMatcher.cs` implements the rule.

## Which codes a case expects

Expectations follow the schema README, not local conventions. If the README changes, change the cases with it.

- **Stage order (§9.2).** VER-1, then SCHEMA, then DIFF-*, then the rest; the validator stops after the first stage that reports. So `2.0` reports INV-VER-1 only, and a `schemaVersion` not in `MAJOR.MINOR` form without leading zeros (`1.00`, `01.0`) reports INV-SCHEMA only. INV-DIFF-1 is not reported when INV-DIFF-2 fails.
- **Duplicate member names (§1, §9.2).** A duplicate member name in any object reports INV-SCHEMA. When the root has two or more `schemaVersion` members, stage 1 is silent whatever their values, so these cases report INV-SCHEMA only, never INV-VER-1. Names compare after unescaping (`schemaVersion` is `schemaVersion`). The `*-duplicate-member-*` cases hold the duplicate in their raw bytes, so never reformat them with a JSON tool: that drops the duplicate. `DuplicateMemberCorpusTests` checks that each case still has exactly the duplicate its name says, and that no other case has one.
- **Path ending in '/' (§2).** Schema `$defs/path` rejects it: INV-SCHEMA (`schema-trailing-slash-anchor-path`, `rs-schema-trailing-slash-path`).
- **No cascades (§9.3).** A rule is not evaluated against an input already reported as unresolved or malformed. Cases that depend on this: `cov-4-unknown-hunk-ref`, `cov-4-file-ref-for-file-with-lines`, `cov-4-unknown-file-ref-with-selection` (INV-COV-4 and INV-COV-6, no COV-5/COV-7), `cov-6-file-unit-with-selection` (INV-COV-6 only, no INV-COV-5: a file unit has no hunk span), `anc-1-inverted-change-anchor` (INV-ANC-1 only, no INV-ANC-3 span check), `grp-2-self-parent` and `grp-2-unknown-parent` (INV-GRP-2 only, no INV-GRP-3), `grp-3-parent-cycle` (INV-GRP-3 only, no INV-GRP-5 for groups on the cycle), `id-1-duplicate-group-id` (the `group://g1` link to the duplicated id counts as resolved; INV-ID-1 reports the fault).
- **Base and umbrella codes (§9.3).** A failing comment anchor reports INV-ANC-1/2 and INV-LNK-4; a failing tour-step anchor reports INV-ANC-1/2 and INV-TOUR-1. A change anchor reports INV-ANC-1 and/or INV-ANC-3, never INV-ANC-2.
- **`pr://` links (§7.1, §7.3, §9.3).** A link is not an anchor in the document: any parse or resolution failure, including an inverted range or a path not in the diff or on a missing side, reports INV-LNK-1 only. The grammar rejects `%2F`, `?side=head` and raw bytes outside `unreserved` such as `+`.

- **Malformed input (§9.2 "Well-formed input", §9.5).** A case whose document is deliberately not well formed has `"malformed": true` in `case.json` and expects exactly one entry, INV-SCHEMA at `""`. It is never positive. `ValidatorCorpusTests.Malformed_flag_matches_the_document_bytes` applies the §9.2 definition (strip one BOM, whole-input UTF-8 check, exactly one value, depth 64) to the raw file bytes in both directions: an unflagged case must be well formed, and a flagged case must be malformed. Never open these documents with `File.ReadAllText` or re-save them in an editor. The `*-invalid-utf8-*` documents hold a raw 0xFF byte, so `.gitattributes` marks them `-text`. Each malformed case has a ReviewState twin (`rs-`), because ReviewState validation runs the same stages 1 and 2.
- **Stage-2 rules at an unsupported version (§9.2 stage 2).** Unpaired surrogate escapes, duplicate members other than a repeated root `schemaVersion`, and typed values are stage-2 faults. At `schemaVersion` "2.0" stage 1 reports INV-VER-1 and stops, so `ver-1-lone-surrogate-escape-at-newer-version` and `ver-1-duplicate-member-nested-newer-version` expect INV-VER-1 only. Every case that is not about the version uses "1.0" (Elrond B1).
- **Typed values (§9.2 stage 2).** The integer and date-time cases are schema-valid under ajv 8 (formats are annotations), so the only fault is the typed-value rule, reported as INV-SCHEMA at the value's pointer, never `""`.
- **References to a duplicated id (§9.3, "The converse").** `id-1-group-cycle-through-duplicated-parent-id` and `id-1-reply-cycle-through-duplicated-reply-target` each hold a cycle that closes whichever duplicate a lookup picks (first or last). The reference counts as resolved and is not followed, so INV-ID-1 only (no INV-GRP-3 or INV-LNK-3).
- **Derivation pins.** `ContractCaseDerivationTests` pins each WI-10 (d) and (e) case as its base case's bytes plus one stated edit, together with its expected codes. A case that loses its fault, or gains a second one, fails there.

## Codes without a negative case

- **INV-RS-4** is a consumer rule, not a validator check (schema README §8, consumer-rule paragraph under the INV-RS table; §9.1). ReviewState validation has no head-SHA input, so no document violates it and the validator never reports it. M0-plan WI-10 exempts it. `ValidatorCorpusTests.ExemptCodes` cites the same paragraph.
