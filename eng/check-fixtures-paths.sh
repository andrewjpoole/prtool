#!/usr/bin/env bash
# Fixtures path check (M0-plan WI-01, threat model T-PII-1).
#
# Fails if any file tracked in the git index under fixtures/ is outside
# fixtures/synthetic/ and is not fixtures/README.md. `git add -f` bypasses
# .gitignore, so this check is the backstop.
#
# It reads the git index only (git ls-files), never the working tree, so it
# never opens anything under fixtures/raw/.
#
# Usage: eng/check-fixtures-paths.sh [repository-directory]   (default: .)
set -euo pipefail

repo="${1:-.}"

# Fail closed if this is not a git repository (an empty listing must not pass by accident).
git -C "$repo" rev-parse --git-dir >/dev/null

listing="$(mktemp)"
trap 'rm -f "$listing"' EXIT

# icase pathspec: on case-insensitive file systems Fixtures/Raw is the same directory.
git -C "$repo" ls-files -z -- ':(icase)fixtures/' > "$listing"

violations=0
while IFS= read -r -d '' path; do
  case "$path" in
    fixtures/README.md | fixtures/synthetic/*) ;;
    *)
      printf 'fixtures path check: tracked file outside fixtures/synthetic/: %s\n' "$path" >&2
      violations=$((violations + 1))
      ;;
  esac
done < "$listing"

if [ "$violations" -ne 0 ]; then
  printf 'fixtures path check: FAILED (%d file(s)). Only fixtures/synthetic/** and fixtures/README.md may be committed.\n' "$violations" >&2
  exit 1
fi

echo 'fixtures path check: OK'
