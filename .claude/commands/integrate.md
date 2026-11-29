---
description: Merge an approved work package into main and re-verify everything
argument-hint: "WP<n>"
---

Integrate $ARGUMENTS.

1. Confirm the package was approved in this session (`/review`). If not, run `/review` first.
2. Apply any `## Requests` that touch shared files yourself on `main` (contracts, csproj, packages) in separate commits before merging.
3. Run `scripts/integrate.sh $ARGUMENTS` (no-ff merge, full verification on `main`).
4. If conflicts or failures: do not force anything; explain the cause, fix on a branch, re-run.
5. If other workers are still running, tell them to `git merge main` in their worktree only if the merged package changes something they depend on.
6. Update `docs/STATUS.md`, then give the owner the teaching summary.
