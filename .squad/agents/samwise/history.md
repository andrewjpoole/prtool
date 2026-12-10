# Samwise — History

## Core Context

- **Role:** Test Engineer
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

### 2026-12-10: WI-10 validator case corpus
- Author invariant cases as single-mutation deltas of the schema README example, then cross-check every case with an independent reference implementation (ref vectors first). It caught a generator bug that would have shipped 4 cases expecting the wrong codes.
- The schema README defines rules but not how overlapping rules report (umbrella codes like INV-LNK-4/INV-TOUR-1 vs INV-ANC-*, cascades after an unresolved ref). Corpus expectations must state a convention explicitly, or the implementer and the corpus disagree silently.
- Read the code list from the README in the coverage test, so a new INV without cases fails the build; guard the regex with a sanity test so it cannot pass vacuously.
- xUnit v3 collapses a skipped [Theory] with MemberData to one skipped test; expect 1 skip, not one per row.
