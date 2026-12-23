# Samwise — History

## Core Context

- **Role:** Test Engineer
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

- 2026-12-10 (WI-03 revision, Elrond W3-R1/W3-R2): Boundary tests must bracket the bound from both sides and in both units. For a code-point limit, test N and N+1 in ASCII and in astral characters (4096 astral = 8192 UTF-16 units). That kills drop-check, off-by-one (>= and > N+1) and count-UTF-16 mutants. For per-list guards, give one theory row per guard, so removing any single guard fails exactly one row. Run the mutation loop as a script: string-replace, build, test, `git checkout --` in a finally. Under -warnaserror, `if (false)` fails to build with CS0162, so use a non-constant mutant such as `x < 0`.

- 2026-12-10 (WI-03 D1/D2): A mutation loop that restores with `git checkout -- <file>` erases uncommitted production edits to that file. It happened to PrToolJson.cs and I had to re-apply the edits. Restore from the in-memory original text, or commit first and restore from HEAD. Also check surviving mutants for equivalence before writing a test: "Length > 9 ? 0 : byLength" survived because SequenceCompareTo still separated the values. The real mutant ("return 0 on overflow") was killed.

- 2026-12-10 (WI-14 revision, Elrond W14-R1/W14-R2, successor to Faramir): A parser-driven doc test fails open on anything its row regex does not match, so classify every table row (header, separator, path) and fail on the rest. "Any depth" user-object checks need an exception for git identities: `commit.author`/`commit.committer` are name/email/date, not GitHub users, so only `date` may follow. Mutation-loop trap: running `dotnet test` from a scratch directory (cwd outside the repo) loses global.json's Microsoft.Testing.Platform opt-in, so every run exits non-zero and every mutant looks "killed", including controls. Always set cwd to the repo, assert the "Test run summary" line is present, record which test failed, and include must-pass controls (here `merged_by.login`, `assignees[].type`).

- 2026-12-10 (PS-R1 successor to Gandalf, m0/plan-schema-followups 25eae07): Check a JSON Schema `pattern` in an ECMA-262 engine (ajv 8 draft 2020-12, with unicodeRegExp on and off). Do not rely on Python re or .NET alone. In ECMA, `.` does not match U+2028/U+2029, so a negative lookahead such as `(?!.*/$)` silently fails to fire across them. Use `[\s\S]*`. Include U+2028 and U+2029 vectors in every path-rule check, and check the mutation one lookahead at a time: reverting any single lookahead to `.*` must fail on its own vector. Terminals render U+2028 as a space, so print vectors with JSON.stringify or escapes when you report them.

### 2026-12-11: WI-R3a redaction §8 traceability and gap fills
- To prove a test fills a gap and does not duplicate one, run each mutant against the whole existing suite. When the only failing test is the new one, that shows both claims at once: the mutant survived every earlier test, and the new test kills it. All 19 detector and engine mutants passed this check. A "Case NN" test name is not evidence of coverage: cases 4, 5, 8, 14, 15, 19 and 33 had named tests and still let boundary, ignore-case and alternation mutants through.
- Gaps cluster in enumerated alternatives (gh[pousr], context-word lists, [?&], [:=,]) and in `^|`/`$|` boundary alternatives. Tests use quoted, mid-line, lower-case inputs, so line edges, canonical header case and the second query parameter are never exercised. Give each alternative its own row (RA-2).
- A canary byte scan must search re-encoded forms. System.Text.Json's default encoder escapes '+', so a base64 secret in a JSON cache file is not a UTF-8 substring. Self-test the scanner with a mutant for each encoding.
- Write a skipped test for a future component so that un-skipping it before wiring fails: assert that something was captured. Have the traceability test check that the skip reason names the WI in the row.
- A mutant that leaves an unused `using` or an always-false guard does not build under -warnaserror. Express it as a value change instead (for example, replace the JSON-escaped bytes with UTF-8 bytes).
### 2026-12-10: WI-10 validator case corpus
- Author invariant cases as single-mutation deltas of the schema README example, then cross-check every case with an independent reference implementation (ref vectors first). It caught a generator bug that would have shipped 4 cases expecting the wrong codes.
- The schema README defines rules but not how overlapping rules report (umbrella codes like INV-LNK-4/INV-TOUR-1 vs INV-ANC-*, cascades after an unresolved ref). Corpus expectations must state a convention explicitly, or the implementer and the corpus disagree silently.
- Read the code list from the README in the coverage test, so a new INV without cases fails the build; guard the regex with a sanity test so it cannot pass vacuously.
- xUnit v3 collapses a skipped [Theory] with MemberData to one skipped test; expect 1 skip, not one per row.
