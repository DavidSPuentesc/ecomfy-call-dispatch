#!/usr/bin/env bash
# Merge an approved work package into main (no-ff keeps history readable) and re-verify main.
# Usage: scripts/integrate.sh WP<n>
set -euo pipefail
source "$(dirname "$0")/lib.sh"
cd "$REPO_ROOT"

WP="$(wp_id "${1:-}")"; BR="$(wp_branch "$WP")"; WT="$(wp_worktree "$WP")"

[ "$(git rev-parse --abbrev-ref HEAD)" = "main" ] || { echo "Run from the main checkout on branch main." >&2; exit 1; }
[ -z "$(git status --porcelain)" ] || { echo "main has uncommitted changes. Commit or stash first." >&2; exit 1; }
[ -d "$WT" ] && [ -n "$(git -C "$WT" status --porcelain)" ] && { echo "Worktree $WT has uncommitted changes. Ask the worker to commit." >&2; exit 1; }

echo "== ownership check =="
git diff --name-only "main...$BR" | sed 's/^/  /'
echo "(review these paths against AGENTS.md section 7 before continuing)"

echo "== verify the branch =="
if [ -d "$WT" ]; then (cd "$WT" && scripts/verify.sh); fi

echo "== merge =="
git merge --no-ff "$BR" -m "merge: integrate $WP ($BR)"

echo "== verify main =="
scripts/verify.sh
echo "Integrated $WP. Update docs/STATUS.md."
