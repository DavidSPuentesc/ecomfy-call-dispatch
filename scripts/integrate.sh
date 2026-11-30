#!/usr/bin/env bash
# Merge an approved work package into main (no-ff keeps history readable). The merge is verified
# before it is committed, so a branch that breaks the combined suite never lands on main.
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

echo "== trial merge (not committed yet) =="
git merge --no-ff --no-commit "$BR" || { git merge --abort; echo "Merge conflict with main. Ask the worker to 'git merge main' in $WT and resolve." >&2; exit 1; }

echo "== verify the combined result before main moves =="
if ! scripts/verify.sh; then
  git merge --abort
  echo "Combined main + $BR fails verification. main was NOT changed." >&2
  exit 1
fi

git commit --no-edit -m "merge: integrate $WP ($BR)"
echo "Integrated $WP. Update docs/STATUS.md."
