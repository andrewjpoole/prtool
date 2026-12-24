# Repository-safety scripts

These scripts run in CI (`.github/workflows/ci.yml`) and locally. They are owned via CODEOWNERS.

## Fixtures path check

`eng/check-fixtures-paths.sh [repo-dir]` fails if any file tracked under `fixtures/` is outside
`fixtures/synthetic/` and is not `fixtures/README.md` (M0-plan WI-01, threat model T-PII-1). It
reads the git index only, never the working tree.

## Secret scan (gitleaks)

The gitleaks version and per-platform SHA-256 checksums are pinned in `eng/gitleaks.pin`.
`eng/gitleaks.sh` downloads only that version, verifies the checksum before unpacking, and scans
git content only (never the working tree), with `--redact` so no matched value is printed.

```sh
eng/gitleaks.sh install   # once per version; installs into .prtool/tools/ (gitignored, 0700)
eng/gitleaks.sh history   # full history; run before every push (CI runs this)
eng/gitleaks.sh staged    # staged changes only
```

There is no snapshot scan: this repository's history is scanned, not the pull requests prtool reads.

Optional pre-commit hook (local only, not installed automatically):

```sh
printf '#!/bin/sh\nexec "$(git rev-parse --show-toplevel)/eng/gitleaks.sh" staged\n' > .git/hooks/pre-commit
chmod +x .git/hooks/pre-commit
```

Configuration is `.gitleaks.toml` (default rules). No allowlist entry may be added without
Faramir's sign-off.

Status (WI-01): pinned to gitleaks 8.30.1. All four checksums in `eng/gitleaks.pin` were verified
against the release's official checksums file on 2026-12-09.
