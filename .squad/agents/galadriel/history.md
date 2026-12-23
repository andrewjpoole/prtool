# Galadriel — History

## Core Context

- **Role:** AI / ML Engineer
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

- 2026-12-10 (WI-R1, branch m0/wi-r1-redaction, f4003c8): A single-pass regex redactor is NOT idempotent. Replacing a token changes its neighbours' context: a `\b`/delimiter boundary can appear next to the placeholder, and placeholder text itself (e.g. `CERTIFICATE_BLOB`) can satisfy a line filter like `cert`. Fixes that held under 90k CsCheck samples per property: run per-line detection to a fixpoint (bounded, fail closed to UNSCANNABLE), evaluate line-context rules with placeholders masked, exclude placeholders from the line-length cap, and never drop a span whose survival changes line-level state (an inline PEM BEGIN marker). Lesson: write the idempotence property first with generators that mix secret fragments, punctuation and existing placeholders; it found three bugs hand-written cases missed. Also: run CsCheck with a temporarily raised iteration count before committing (env overrides do not beat an explicit `iter:`).
- 2026-12-10 (WI-10 successor, branch m0/wi-10-validator-cases, e937d7e): A negative case only discriminates if everything except the one fault would pass. For grammar cases (`%2F`, `?side=head`, raw `+`) mutate a link that otherwise resolves to a file in the diff (raw `+` needed a diff that actually contains `notes+todo.md`, so derive from the positive `valid-lowercase-percent-encoding` case), else a lenient parser still fails it for the wrong reason. Do not pin a pointer the README does not fix (COV-6 `/selection` vs the change): set-based matching plus an invented pointer is a hidden convention. When a case adds a change with an unresolved ref, add it as a new change rather than repointing an existing one, or the orphaned unit adds INV-COV-1.

### 2026-12-11: WI-R2 detectors (m0/wi-r2-detectors 85f8da3, aa9107b, 1fe7872)
- Learning: running mutations at authoring time pays for itself. 235 mutants found two real test gaps (a digit-first call shape, an unasserted quote boundary), one redundant dedupe clause (it was already covered by the overlap check, so I deleted it), and three equivalent constraints duplicated between a regex and its refiner. Write the "just below the threshold" rows (entropy 2.906 vs 3.0, 2.985 vs 3.0 for hex) up front: a single "well below" row never kills a lowered-threshold mutant.
- Learning: a test that iterates the implementation's own allowlist cannot kill a removed member. List the members independently in the test (RA-2).
- Learning: read spec patterns as code. The §3.4 identifier guard, read literally, skipped every letter-first env secret, and the "( or [ after the value" guard could never fire because the value class contains them. Implement the fail-closed reading and flag it to the spec owner.
- Learning: the shared scratchpad is used by other agents' sessions (my mutate.py was overwritten). Keep scripts and results in a private subdirectory.
