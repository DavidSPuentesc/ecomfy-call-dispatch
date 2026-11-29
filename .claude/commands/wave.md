---
description: Dispatch the next wave of work packages in parallel (worktrees + Codex/Claude workers)
argument-hint: "[wave number or list of WPs, e.g. 1 or WP1,WP3,WP5]"
---

You are the orchestrator. Dispatch the wave: $ARGUMENTS (if empty, pick the next wave from `docs/work-packages/README.md` whose dependencies are integrated).

1. Confirm preconditions: `contracts-v1` tag exists, `main` is clean and builds, dependencies of each package are integrated (check `docs/STATUS.md`).
2. Limit concurrency to 4 workers. If more packages are ready, queue the rest.
3. For each package: `scripts/worktree.sh create WP<n>` (also restores NuGet/npm in the worktree), then launch `scripts/run-agent.sh <agent> WP<n>` with `run_in_background`. Default agents: Codex for WP1, WP3, WP4, WP5, WP6; Claude for WP7, WP8, WP9. WP2 and WP10 are yours: work them yourself in their worktrees.
4. Tell the owner, in a short table, which agent runs which package and where the logs are (`../ecomfy-wt/logs/`).
5. While workers run, do your own package (usually WP2) and poll with `git -C ../ecomfy-wt/WP<n> log --oneline -5` and `ls docs/reports/`. Do not edit paths owned by running workers.
6. When a worker finishes, run `/review WP<n>`.
