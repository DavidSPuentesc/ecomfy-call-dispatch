---
description: Board summary - packages, running agents, reports, blockers
---

Summarize the project state in under 15 lines.

1. Read `docs/STATUS.md`.
2. For each worktree in `git worktree list`: last commit, whether `docs/reports/WP<n>-report.md` exists, whether it has open `## Requests`.
3. Check for running worker processes (`ps` for `codex` / `claude -p`) and the tail of their logs in `../ecomfy-wt/logs/`.
4. Report: done, running, ready to review, blocked (and why), next recommended action. Update `docs/STATUS.md` if it drifted from reality.
