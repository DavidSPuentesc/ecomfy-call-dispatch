#!/usr/bin/env bash
# Run a worker (Codex or Claude Code, headless) inside the worktree of one work package.
# Usage: scripts/run-agent.sh <claude|codex> WP<n> [--review] [--extra "follow-up instructions"]
#
# Environment overrides:
#   CODEX_FLAGS   flags for `codex exec`. Default: --full-auto (workspace write, no network).
#                 Verify with `codex exec --help`; CLI flags change between versions.
#                 If the sandbox blocks Docker/network you can pass a looser sandbox, at your own risk.
#   CLAUDE_FLAGS  extra flags for `claude -p` (default: acceptEdits + a tool allowlist, see below).
#   VERIFY_FLAGS  flags passed to scripts/verify.sh in the worker prompt (default: --unit for Codex).
set -euo pipefail
source "$(dirname "$0")/lib.sh"

AGENT="${1:-}"; WP="$(wp_id "${2:-}")"; shift 2 || true
REVIEW=0; EXTRA=""
while [ $# -gt 0 ]; do
  case "$1" in
    --review) REVIEW=1 ;;
    --extra) EXTRA="${2:-}"; shift ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
  shift
done
[ "$AGENT" = "claude" ] || [ "$AGENT" = "codex" ] || { echo "Usage: run-agent.sh <claude|codex> WP<n> [--review] [--extra \"...\"]" >&2; exit 2; }

BR="$(wp_branch "$WP")"; WT="$(wp_worktree "$WP")"; WPFILE="$(basename "$(wp_file "$WP")")"
[ -d "$WT" ] || { echo "Worktree missing. Run: scripts/worktree.sh create $WP" >&2; exit 1; }
mkdir -p "$LOG_DIR"
dotnet_env

# Sandboxed agents (Codex) usually cannot reach Docker, so they verify with unit tests only.
if [ -z "${VERIFY_FLAGS:-}" ]; then
  if [ "$AGENT" = "codex" ]; then VERIFY_FLAGS="--unit"; else VERIFY_FLAGS=""; fi
fi

if [ "$REVIEW" -eq 1 ]; then
  PROMPT="[REVIEWER $WP] You are a read-only reviewer. Do NOT modify any file except your review report. Read AGENTS.md and docs/work-packages/$WPFILE. Review the diff 'git diff main...$BR' against: file ownership (AGENTS.md section 7), business invariants (section 4), engineering rules (section 6), determinism of tests, and defensibility by the owner. Write docs/reports/$WP-review-$AGENT.md with: verdict (APPROVE or CHANGES REQUIRED), blockers with file:line and exact fix, non-blocking notes, and one evaluator question with its answer. Commit that file only. $EXTRA"
  SUFFIX="review-$AGENT"
else
  PROMPT="[WORKER $WP] You are the worker for work package $WP in this repository (worktree $WT, branch $BR). Read AGENTS.md completely, then docs/work-packages/$WPFILE and the docs it references (docs/00-brief.md, docs/01-architecture.md, docs/02-contracts.md, docs/03-test-plan.md). Implement exactly its scope and acceptance criteria. Edit only the paths this package owns. Write tests first for anything stateful or concurrent. Run 'scripts/verify.sh $VERIFY_FLAGS' and fix until green. Then write docs/reports/$WP-report.md (what you did, files touched, how to run it, assumptions, known limits, '## Requests' for anything needing a shared-file change, '## AI usage notes' on what you generated vs. had to correct). Commit in small Conventional Commits and stop. Do not merge, push, or start other agents. $EXTRA"
  SUFFIX="$AGENT"
fi

LOG="$LOG_DIR/$WP-$SUFFIX.log"
echo "Running $AGENT on $WP in $WT (log: $LOG)"
cd "$WT"

if [ "$AGENT" = "claude" ]; then
  ALLOWED='Read Edit Write Grep Glob Bash(dotnet *) Bash(git status*) Bash(git diff*) Bash(git log*) Bash(git add*) Bash(git commit*) Bash(npm *) Bash(docker compose *) Bash(scripts/*) WebSearch WebFetch'
  # shellcheck disable=SC2086
  claude -p "$PROMPT" --permission-mode acceptEdits --allowedTools $ALLOWED ${CLAUDE_FLAGS:-} 2>&1 | tee "$LOG"
else
  # shellcheck disable=SC2086
  codex exec --cd "$WT" ${CODEX_FLAGS:---full-auto} "$PROMPT" 2>&1 | tee "$LOG"
fi

if [ "$REVIEW" -eq 1 ]; then
  echo "Finished $AGENT review of $WP. Report: $WT/docs/reports/$WP-review-$AGENT.md"
else
  echo "Finished $AGENT on $WP. Report: $WT/docs/reports/$WP-report.md"
fi
