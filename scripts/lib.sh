#!/usr/bin/env bash
# Shared helpers. Source this file; do not execute it.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WT_ROOT="$(dirname "$REPO_ROOT")/ecomfy-wt"
LOG_DIR="$WT_ROOT/logs"

# Normalizes "wp3", "WP3" or "3" to "WP3".
wp_id() {
  local raw="${1:-}"
  raw="${raw#[Ww][Pp]}"
  [[ "$raw" =~ ^[0-9]+$ ]] || { echo "Invalid work package: '${1:-}' (use WP1..WP10)" >&2; return 1; }
  echo "WP${raw}"
}

# Branch name for a work package.
wp_branch() {
  case "$1" in
    WP1) echo "wp/1-domain" ;;
    WP2) echo "wp/2-persistence" ;;
    WP3) echo "wp/3-application" ;;
    WP4) echo "wp/4-api" ;;
    WP5) echo "wp/5-simulator" ;;
    WP6) echo "wp/6-web" ;;
    WP7) echo "wp/7-scenarios" ;;
    WP8) echo "wp/8-reto1" ;;
    WP9) echo "wp/9-docs" ;;
    WP10) echo "wp/10-hardening" ;;
    *) echo "No branch mapped for $1 (WP0 works directly on main)" >&2; return 1 ;;
  esac
}

wp_worktree() { echo "$WT_ROOT/$1"; }

# Path of the work package description file.
wp_file() {
  local f
  f=$(ls "$REPO_ROOT"/docs/work-packages/"$1"-*.md 2>/dev/null || true)
  [ -n "$f" ] || { echo "No description file for $1" >&2; return 1; }
  [ "$(echo "$f" | wc -l)" -eq 1 ] || { echo "More than one description file for $1:" >&2; echo "$f" >&2; return 1; }
  echo "$f"
}

# Sandbox flags for `codex exec` in checkout $1, stored in the array CODEX_ARGS.
# workspace-write protects .git, and a worktree's git data lives in the main repo's .git,
# so that folder is added as writable; without it the worker cannot commit.
codex_args() {
  if [ -n "${CODEX_FLAGS:-}" ]; then
    read -r -a CODEX_ARGS <<< "$CODEX_FLAGS"
  else
    CODEX_ARGS=(-s workspace-write --add-dir "$(git -C "$1" rev-parse --path-format=absolute --git-common-dir)")
  fi
}

# Quiet, non-interactive dotnet (no telemetry, no first-run prompt). It does NOT redirect
# NuGet or SDK caches into the worktree; worktree.sh restores packages outside the sandbox.
dotnet_env() {
  export DOTNET_NOLOGO=1
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
  export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
}
