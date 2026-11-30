#!/usr/bin/env bash
# Verification entry point used by workers, reviewers and the orchestrator.
# Usage: scripts/verify.sh [--unit] [--race] [--repeat N] [--filter EXPR]
#   --unit       build + Domain, Application and Simulator tests only (no Docker needed; used by sandboxed workers)
#   --race       build + the simultaneous-accept race tests only (needs Docker)
#   --repeat N   repeat the test run N times (determinism check)
#   --filter     dotnet test filter expression, e.g. "FullyQualifiedName~Scenarios"
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

UNIT=0; RACE=0; REPEAT=1; FILTER=""
while [ $# -gt 0 ]; do
  case "$1" in
    --unit) UNIT=1 ;;
    --race) RACE=1 ;;
    --repeat) REPEAT="${2:?--repeat needs a number}"; shift ;;
    --filter) FILTER="${2:?--filter needs an expression}"; shift ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
  shift
done

if ! compgen -G "./*.sln" >/dev/null && ! compgen -G "./*.slnx" >/dev/null; then
  # Packages without code (e.g. WP8 docs) have nothing to build yet.
  echo "No solution yet (before WP0). Nothing to verify."; exit 0
fi

echo "== build =="
dotnet build -warnaserror --nologo -v q

run_tests() {
  if [ "$RACE" -eq 1 ]; then
    dotnet test tests/Dispatch.Integration.Tests --no-build --nologo --filter "FullyQualifiedName~three_agents_accept_simultaneously"
  elif [ "$UNIT" -eq 1 ]; then
    for p in tests/Dispatch.Domain.Tests tests/Dispatch.Application.Tests tests/Dispatch.Simulator.Tests; do
      if [ -n "$FILTER" ]; then dotnet test "$p" --no-build --nologo --filter "$FILTER"
      else dotnet test "$p" --no-build --nologo; fi
    done
  elif [ -n "$FILTER" ]; then
    dotnet test --no-build --nologo --filter "$FILTER"
  else
    dotnet test --no-build --nologo
  fi
}

for i in $(seq 1 "$REPEAT"); do
  echo "== tests (run $i of $REPEAT) =="
  run_tests
done

if [ "$UNIT" -eq 0 ] && [ "$RACE" -eq 0 ] && [ -f web/package.json ] && [ -d web/node_modules ]; then
  echo "== web build =="
  npm --prefix web run build --silent
fi
echo "verify OK"
