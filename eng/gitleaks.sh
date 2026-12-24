#!/usr/bin/env bash
# Runs the pinned gitleaks release over git content only (ADR-0001 §8, M0-plan WI-01).
# The same script and pin are used in CI and locally.
#
#   eng/gitleaks.sh install   Download the pinned release, verify its SHA-256 against
#                             eng/gitleaks.pin, and unpack the binary into the tools dir.
#   eng/gitleaks.sh history   Scan the full git history (run before a push; CI runs this).
#   eng/gitleaks.sh staged    Scan staged changes only (optional pre-commit hook).
#
# history and staged scan git objects, never the working tree, so they never read fixtures/raw/ or
# .prtool/ content that is not committed. --redact keeps matched values out of its output.
# There is deliberately no mode that scans snapshots: finding secrets in the benchmark repository is
# not prtool's job.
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

scan() {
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
  *) echo "usage: eng/gitleaks.sh install|history|staged" >&2; exit 2 ;;
esac
