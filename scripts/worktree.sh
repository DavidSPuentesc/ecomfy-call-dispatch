#!/usr/bin/env bash
# Manage one git worktree per work package so parallel agents never share a working directory.
# Usage: scripts/worktree.sh create WP3 | remove WP3 | list
set -euo pipefail
source "$(dirname "$0")/lib.sh"
cd "$REPO_ROOT"

cmd="${1:-list}"

case "$cmd" in
  create)
    WP="$(wp_id "${2:-}")"; BR="$(wp_branch "$WP")"; WT="$(wp_worktree "$WP")"
    git rev-parse --verify --quiet contracts-v1 >/dev/null || echo "WARN: tag contracts-v1 not found (WP8 can still run; code packages should wait)."
    mkdir -p "$WT_ROOT" "$LOG_DIR"
    if [ -d "$WT" ]; then echo "Worktree already exists: $WT"; exit 0; fi
    if git show-ref --verify --quiet "refs/heads/$BR"; then
      git worktree add "$WT" "$BR"
    else
      git worktree add -b "$BR" "$WT" main
    fi
    # Restore dependencies here (outside the agent sandbox) so sandboxed workers can build offline.
    dotnet_env
    if compgen -G "$WT/*.sln" >/dev/null || compgen -G "$WT/*.slnx" >/dev/null; then
      (cd "$WT" && dotnet restore >/dev/null) || echo "WARN: dotnet restore failed in $WT"
    fi
    if [ "$WP" = "WP6" ] && [ -f "$WT/web/package.json" ]; then
      (cd "$WT" && npm --prefix web install >/dev/null) || echo "WARN: npm install failed in $WT/web"
    fi
    echo "Created $WT on branch $BR"
    ;;
  remove)
    WP="$(wp_id "${2:-}")"; WT="$(wp_worktree "$WP")"
    git worktree remove "$WT"        # refuses if there are uncommitted changes (intentional)
    echo "Removed $WT (branch kept)"
    ;;
  list)
    git worktree list
    ;;
  *)
    echo "Usage: scripts/worktree.sh create WP<n> | remove WP<n> | list" >&2; exit 2 ;;
esac
