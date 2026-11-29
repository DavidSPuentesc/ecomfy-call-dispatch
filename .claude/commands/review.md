---
description: Review a finished work package (ownership, verify, code-reviewer, cross-model review)
argument-hint: "WP<n>"
---

Review work package $ARGUMENTS before integration.

1. In its worktree run `scripts/verify.sh` (add `--race` for WP2, WP4, WP7). Stop and report if it fails.
2. Ownership check: `git diff --name-only main...<branch>`; every path must be owned by the package (AGENTS.md section 7). Shared-file edits are blockers.
3. Read `docs/reports/WP<n>-report.md`, especially `## Requests` and `## AI usage notes`.
4. Run the `code-reviewer` subagent on the branch. For WP2, WP3, WP4, WP7 also run `concurrency-auditor`.
5. Cross-model review: if the package was written by Codex you are the reviewer; if it was written by a Claude worker or by you, run `scripts/run-agent.sh codex WP<n> --review` and read `docs/reports/WP<n>-review-codex.md`.
6. Decide: APPROVE (then `/integrate WP<n>`) or CHANGES REQUIRED (send precise fixes back by re-running the worker with a follow-up prompt, or fix them yourself if small).
7. Give the owner the 5-line teaching summary from CLAUDE.md.
