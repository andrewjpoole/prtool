# Synthetic fixtures

The only committable fixtures in this repository (ADR-0001 §2, M0-plan §1).

- Everything here is hand-written or generated. Nothing is copied or derived from a real PR
  snapshot (`fixtures/raw/`, local only and gitignored) without a recorded user decision.
- No secret-shaped literals. Fake secrets are built at runtime by the seeded `FakeSecretFactory`
  (redaction-spec §8).
- CI fails if any tracked file under `fixtures/` is outside `fixtures/synthetic/` and
  `fixtures/README.md` (`eng/check-fixtures-paths.sh`).
- Diff fixtures (`*.diff`, `*.patch`) are stored byte-for-byte (`.gitattributes`).
