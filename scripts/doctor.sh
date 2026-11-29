#!/usr/bin/env bash
# Checks that the tools needed by the project and by the agents are available.
set -u

ok=0
check() {
  local name="$1" cmd="$2" required="${3:-required}"
  if command -v "$cmd" >/dev/null 2>&1; then
    printf '  [ok]   %-12s %s\n' "$name" "$("$cmd" --version 2>&1 | head -n 1)"
  else
    printf '  [MISS] %-12s (%s)\n' "$name" "$required"
    [ "$required" = "required" ] && ok=1
  fi
}

echo "Tool check"
check "git" git
check "dotnet" dotnet
check "docker" docker
check "node" node
check "npm" npm
check "claude" claude optional
check "codex" codex optional

if command -v docker >/dev/null 2>&1; then
  if docker info >/dev/null 2>&1; then echo "  [ok]   docker daemon is running"
  else echo "  [MISS] docker daemon is not reachable (start Docker Desktop)"; ok=1; fi
fi

if command -v dotnet >/dev/null 2>&1; then
  echo "  dotnet SDKs: $(dotnet --list-sdks | tr '\n' ' ')"
fi

[ "$ok" -eq 0 ] && echo "All required tools present." || echo "Install the missing tools above, then re-run."
exit "$ok"
