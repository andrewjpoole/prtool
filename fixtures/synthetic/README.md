# Synthetic fixtures

The only committable fixtures in this repository (ADR-0001 §2, M0-plan §1).

- Everything here is hand-written or generated. Nothing is copied or derived from a real PR
  snapshot (`fixtures/raw/`, local only and gitignored) without a recorded user decision.
- No secret-shaped literals. Fake secrets are built at runtime by the seeded `FakeSecretFactory`
  (redaction-spec §8).
- CI fails if any tracked file under `fixtures/` is outside `fixtures/synthetic/` and
  `fixtures/README.md` (`eng/check-fixtures-paths.sh`).
- Diff fixtures (`*.diff`, `*.patch`) are stored byte-for-byte (`.gitattributes`).
- `diff/`: hand-written unified diffs for the diff parser (M0-plan WI-02). Each file needs an
  expectation in `tests/PrTooling.Core.Tests/Diff/DiffFixtureTests.cs`. Keep them byte-exact:
  blank context lines are a single space, and `crlf-content.diff` holds deliberate CR bytes
  (`.editorconfig` turns off whitespace trimming for `*.diff`).
