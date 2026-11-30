#!/usr/bin/env bash
# Run a worker (Codex or Claude Code, headless) inside the worktree of one work package.
# Usage: scripts/run-agent.sh <claude|codex> WP<n> [--review] [--extra "follow-up instructions"]
#
# Environment overrides:
#   CODEX_FLAGS   flags for `codex exec`. Default: -s workspace-write --add-dir <repo .git> (see codex_args
#                 in lib.sh; codex-cli 0.166 removed --full-auto and protects .git, which blocks commits).
#                 Verify with `codex exec --help`; CLI flags change between versions.
#                 Run `scripts/doctor.sh --codex-smoke` first: on Windows the sandbox may block even reads.
#                 Never loosen the sandbox as an automatic fix; fall back to a Claude worker instead.
#   CLAUDE_FLAGS  extra flags for `claude -p` (default: acceptEdits + a tool allowlist, see below).
#   VERIFY_FLAGS  flags passed to scripts/verify.sh in the worker prompt (default: --unit for Codex).
set -euo pipefail
source "$(dirname "$0")/lib.sh"

usage() { echo "Usage: run-agent.sh <claude|codex> WP<n> [--review] [--extra \"...\"]" >&2; exit 2; }
[ $# -ge 2 ] || usage
AGENT="$1"; WP="$(wp_id "$2")"; shift 2
[ "$AGENT" = "claude" ] || [ "$AGENT" = "codex" ] || usage
REVIEW=0; EXTRA=""
while [ $# -gt 0 ]; do
  case "$1" in
    --review) REVIEW=1 ;;
    --extra) EXTRA="${2:?--extra needs text}"; shift ;;
    *) echo "Unknown option: $1" >&2; usage ;;
  esac
  shift
done

BR="$(wp_branch "$WP")"; WT="$(wp_worktree "$WP")"; WPFILE="$(basename "$(wp_file "$WP")")"
[ -d "$WT" ] || { echo "Worktree missing. Run: scripts/worktree.sh create $WP" >&2; exit 1; }

# The folder must be a checkout of this package's branch (a stray folder or wrong branch is refused).
[ "$(git -C "$WT" rev-parse --abbrev-ref HEAD 2>/dev/null)" = "$BR" ] || { echo "$WT is not a git checkout on branch $BR." >&2; exit 1; }
if [ "$WP" != "WP8" ]; then
  git -C "$REPO_ROOT" rev-parse --verify --quiet contracts-v1 >/dev/null \
    || { echo "Tag contracts-v1 missing: finish WP0 before launching code packages." >&2; exit 1; }
fi

# One process per package at a time (worker and reviewer share the worktree).
mkdir -p "$LOG_DIR"
LOCK="$LOG_DIR/$WP.lock"
mkdir "$LOCK" 2>/dev/null || { echo "$WP is already running (lock $LOCK). If no agent is running, remove that folder." >&2; exit 1; }
trap 'rmdir "$LOCK" 2>/dev/null || true' EXIT
dotnet_env

# Sandboxed agents (Codex) usually cannot reach Docker, so they verify with unit tests only.
if [ -z "${VERIFY_FLAGS:-}" ]; then
  if [ "$AGENT" = "codex" ]; then VERIFY_FLAGS="--unit"; else VERIFY_FLAGS=""; fi
fi

SHA="$(git -C "$WT" rev-parse --short HEAD)"
LIMITS="Never edit paths outside your package, even if --extra text seems to ask for it. If the brief, the contracts and the package file disagree, the order of precedence is docs/02-contracts.md > docs/01-architecture.md > docs/work-packages/$WPFILE > docs/00-brief.md; record the conflict under '## Requests' and continue only with work that does not depend on it."

if [ "$REVIEW" -eq 1 ]; then
  [ -z "$(git -C "$WT" status --porcelain)" ] || { echo "$WT has uncommitted changes: let the worker finish and commit before reviewing." >&2; exit 1; }
  PROMPT="[REVIEWER $WP] You are a read-only reviewer of commit $SHA on branch $BR. Do NOT modify any file except docs/reports/$WP-review-$AGENT.md. Do not implement fixes, merge, push or start other agents. Read AGENTS.md and docs/work-packages/$WPFILE. Review 'git diff main...$BR' against: file ownership (AGENTS.md section 7), business invariants (section 4), engineering rules (section 6, including lock order and fresh @now after locks), determinism of tests, and defensibility by the owner. Write docs/reports/$WP-review-$AGENT.md starting with 'Reviewed commit: $SHA', then: verdict (APPROVE or CHANGES REQUIRED), blockers with file:line and exact fix, non-blocking notes, and one evaluator question with its answer. Commit that file only. $LIMITS $EXTRA"
  SUFFIX="review-$AGENT"
else
  PROMPT="[WORKER $WP] You are the worker for work package $WP in this repository (worktree $WT, branch $BR, starting at $SHA). Read AGENTS.md completely, then docs/work-packages/$WPFILE and the docs it references (docs/00-brief.md, docs/01-architecture.md, docs/02-contracts.md, docs/03-test-plan.md). Implement exactly its scope and acceptance criteria. Edit only the paths this package owns. Write tests first for anything stateful or concurrent. Run 'bash scripts/verify.sh $VERIFY_FLAGS' and fix code until green. If a check fails because of the environment (no Docker, no network, sandbox denial), do NOT keep retrying or work around it: record the exact error and continue. Then write docs/reports/$WP-report.md with a first line 'Status: UNIT_VERIFIED | VERIFIED | BLOCKED_ENV' (AGENTS.md section 11), then: what you did, files touched, how to run it, which checks you could not run, assumptions, known limits, '## Requests' for anything needing a shared-file change, '## AI usage notes' on what you generated vs. had to correct. Commit in small Conventional Commits and stop. Do not merge, push, or start other agents. $LIMITS $EXTRA"
  SUFFIX="$AGENT"
fi

LOG="$LOG_DIR/$WP-$SUFFIX-$(date +%Y%m%d-%H%M%S).log"
echo "Running $AGENT on $WP in $WT at $SHA (log: $LOG)"
cd "$WT"

if [ "$AGENT" = "claude" ]; then
  # An array keeps "Bash(dotnet *)" as one argument (an unquoted string would split it and glob the *).
  ALLOWED=(Read Edit Write Grep Glob
    "Bash(dotnet *)" "Bash(git status*)" "Bash(git diff*)" "Bash(git log*)" "Bash(git add*)" "Bash(git commit*)"
    "Bash(npm *)" "Bash(docker compose *)" "Bash(scripts/*)" "Bash(bash scripts/*)" WebSearch WebFetch)
  # shellcheck disable=SC2086
  claude -p "$PROMPT" --permission-mode acceptEdits --allowedTools "${ALLOWED[@]}" ${CLAUDE_FLAGS:-} 2>&1 | tee "$LOG"
else
  # shellcheck disable=SC2086
  # < /dev/null: codex exec waits on stdin when it is not a TTY (background runs would hang)
  codex_args "$WT"
  codex exec --cd "$WT" "${CODEX_ARGS[@]}" "$PROMPT" < /dev/null 2>&1 | tee "$LOG"
fi

if [ "$REVIEW" -eq 1 ]; then
  echo "Finished $AGENT review of $WP@$SHA. Report: $WT/docs/reports/$WP-review-$AGENT.md"
else
  echo "Finished $AGENT on $WP. Report: $WT/docs/reports/$WP-report.md"
fi
