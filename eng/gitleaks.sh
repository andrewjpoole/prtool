#!/usr/bin/env bash
# Runs the pinned gitleaks release over git content only (ADR-0001 §8, M0-plan WI-01).
# The same script and pin are used in CI and locally.
#
#   eng/gitleaks.sh install   Download the pinned release, verify its SHA-256 against
#                             eng/gitleaks.pin, and unpack the binary into the tools dir.
#   eng/gitleaks.sh history   Scan the full git history (run before a push; CI runs this).
#   eng/gitleaks.sh staged    Scan staged changes only (optional pre-commit hook).
#   eng/gitleaks.sh snapshot <dir>
#                             Scan one snapshot's author-visible partition (M0-plan WI-07,
#                             ADR-0002 condition (d)). Run it before authoring. See below.
#
# history and staged scan git objects, never the working tree, so they never read fixtures/raw/ or
# .prtool/ content that is not committed. --redact keeps matched values out of its output.
#
# snapshot is the one mode that reads the working tree, so it is narrow:
#   - <dir> must be a directory named author-visible. The check uses the canonical path (every
#     symbolic link resolved), so a link to the raw root or to eval-only is refused, as is any
#     directory that is, or contains, the raw root (fixtures/raw), or lies inside eval-only/.
#   - gitleaks runs `dir --redact` with no verbose or debug logging and without following links.
#     Its own stdout and stderr are discarded (they can quote matched lines). The only output is
#     one line per finding: rule, line and path relative to <dir>, from a report template that has
#     no Secret, Match or Line-text field. The report file is written 0600 in a temp directory and
#     removed on exit. A secret value, or any part of one, is never printed.
#   - Exit 0: no finding. 1: findings (they stop the authoring run). 2: refused or failed.
#
# Tools dir: $GITLEAKS_TOOLS_DIR, default .prtool/tools (gitignored, created 0700).
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
# shellcheck source=eng/gitleaks.pin
. "$repo_root/eng/gitleaks.pin"

tools_dir="${GITLEAKS_TOOLS_DIR:-$repo_root/.prtool/tools}"
install_dir="$tools_dir/gitleaks/$GITLEAKS_VERSION"
binary="$install_dir/gitleaks"

platform() {
  local os arch
  case "$(uname -s)" in
    Linux) os=linux ;;
    Darwin) os=darwin ;;
    *) echo "gitleaks.sh: unsupported OS $(uname -s)" >&2; exit 2 ;;
  esac
  case "$(uname -m)" in
    x86_64 | amd64) arch=x64 ;;
    arm64 | aarch64) arch=arm64 ;;
    *) echo "gitleaks.sh: unsupported architecture $(uname -m)" >&2; exit 2 ;;
  esac
  echo "${os}_${arch}"
}

sha256_of() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$1" | cut -d' ' -f1
  else
    shasum -a 256 "$1" | cut -d' ' -f1
  fi
}

# Named do_install, not install: a function called install would shadow /usr/bin/install, so the
# 'command install' line below would recurse (re-downloading forever). Enforced by
# ShellScriptTests in PrTooling.Architecture.Tests.
do_install() {
  local plat expected_var expected asset url actual
  plat="$(platform)"
  expected_var="GITLEAKS_SHA256_${plat}"
  expected="${!expected_var:-}"
  if ! [[ "$expected" =~ ^[0-9a-f]{64}$ ]]; then
    echo "gitleaks.sh: no pinned SHA-256 for ${plat} in eng/gitleaks.pin; refusing to install an unverified binary." >&2
    exit 2
  fi

  asset="gitleaks_${GITLEAKS_VERSION}_${plat}.tar.gz"
  url="https://github.com/gitleaks/gitleaks/releases/download/v${GITLEAKS_VERSION}/${asset}"

  # Downloaded archives are untrusted until verified: use a fresh, empty directory.
  # EXIT, not RETURN: it also fires on the exit-2 paths (checksum mismatch, curl or tar failure).
  work="$(mktemp -d)"
  trap 'rm -rf "${work:-}"' EXIT
  curl --proto '=https' --tlsv1.2 --fail --silent --show-error --location --output "$work/$asset" "$url"

  actual="$(sha256_of "$work/$asset")"
  if [ "$actual" != "$expected" ]; then
    echo "gitleaks.sh: checksum mismatch for ${asset}; not installing." >&2
    exit 2
  fi

  umask 077
  mkdir -p "$install_dir"
  chmod 700 "$tools_dir" 2>/dev/null || true
  tar -xzf "$work/$asset" -C "$work" gitleaks
  command install -m 0755 "$work/gitleaks" "$binary"
  echo "gitleaks.sh: installed gitleaks ${GITLEAKS_VERSION} (${plat}), checksum verified."
}

require_binary() {
  if [ ! -x "$binary" ]; then
    echo "gitleaks.sh: gitleaks ${GITLEAKS_VERSION} is not installed; run 'eng/gitleaks.sh install'." >&2
    exit 2
  fi
  local version
  version="$("$binary" version)"
  if [ "${version#v}" != "$GITLEAKS_VERSION" ]; then
    echo "gitleaks.sh: installed gitleaks reports ${version}, expected ${GITLEAKS_VERSION}." >&2
    exit 2
  fi
}

# The canonical (symbolic links resolved) path of an existing directory, or nothing.
canonical_dir() {
  ( cd -- "$1" 2>/dev/null && pwd -P )
}

snapshot_scan() {
  local given="${1:-}" target base raw_root repo_canonical raw_canonical report_dir report status line rule file
  if [ -z "$given" ] || [ "$#" -ne 1 ] || [ "${given#-}" != "$given" ]; then
    echo "usage: eng/gitleaks.sh snapshot <snapshot-dir>/author-visible" >&2
    exit 2
  fi
  require_binary

  target="$(canonical_dir "$given")"
  if [ -z "$target" ]; then
    echo "gitleaks.sh: refused: '$given' is not a readable directory." >&2
    exit 2
  fi

  repo_canonical="$(canonical_dir "$repo_root")"
  raw_root="$repo_canonical/fixtures/raw"
  raw_canonical="$(canonical_dir "$raw_root" || true)"
  [ -n "$raw_canonical" ] && raw_root="$raw_canonical"

  base="${target##*/}"
  if [ "$target" = "$raw_root" ] || [ "${raw_root#"$target"/}" != "$raw_root" ]; then
    echo "gitleaks.sh: refused: '$given' is, or contains, the raw root. Scan <snapshot>/author-visible only." >&2
    exit 2
  fi
  case "/$target/" in
    */eval-only/*)
      echo "gitleaks.sh: refused: '$given' is in the eval-only partition. Never scan it." >&2
      exit 2
      ;;
  esac
  if [ "$base" != "author-visible" ]; then
    echo "gitleaks.sh: refused: '$given' is not an author-visible directory (after resolving links). Scan <snapshot>/author-visible only." >&2
    exit 2
  fi

  umask 077
  report_dir="$(mktemp -d)"
  trap 'rm -rf "${report_dir:-}"' EXIT
  report="$report_dir/report.txt"
  # No Secret, Match or line-text field: rule, line and file only.
  printf '%s\n' '{{ range . }}{{ .RuleID }} {{ .StartLine }} {{ .File }}' '{{ end }}' > "$report_dir/template.tmpl"

  status=0
  "$binary" dir --no-banner --redact --exit-code 1 --config "$repo_root/.gitleaks.toml" \
    --report-format template --report-template "$report_dir/template.tmpl" --report-path "$report" \
    "$target" >"$report_dir/gitleaks.out" 2>&1 || status=$?

  case "$status" in
    0) echo "gitleaks.sh: snapshot clean: no findings in $target"; return 0 ;;
    1)
      echo "gitleaks.sh: FINDINGS in the author-visible partition (rule, line, file; values are never printed):" >&2
      while read -r rule line file; do
        [ -n "$rule" ] && echo "  $rule  line $line  ${file#"$target"/}" >&2
      done < "$report"
      echo "gitleaks.sh: do not start an authoring run on this snapshot." >&2
      exit 1
      ;;
    *)
      echo "gitleaks.sh: gitleaks failed (exit $status); its output is withheld because it can quote matched lines." >&2
      exit 2
      ;;
  esac
}

scan() {
  require_binary
  "$binary" git --no-banner --redact --exit-code 1 --config "$repo_root/.gitleaks.toml" "$@" "$repo_root"
}

case "${1:-}" in
  install) do_install ;;
  history) scan ;;
  staged) scan --staged ;;
  snapshot) shift; snapshot_scan "$@" ;;
  *) echo "usage: eng/gitleaks.sh install|history|staged|snapshot <dir>" >&2; exit 2 ;;
esac
