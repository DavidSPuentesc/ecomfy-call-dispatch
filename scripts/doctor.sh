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

# --codex-smoke: prove the Codex sandbox can do what a worker needs, in a throwaway repo,
# with the same flags run-agent.sh uses. Gate for assigning packages to Codex.
if [ "${1:-}" = "--codex-smoke" ] && command -v codex >/dev/null 2>&1; then
  source "$(dirname "$0")/lib.sh"
  SMOKE="$WT_ROOT/codex-smoke"
  rm -rf "$SMOKE"; mkdir -p "$SMOKE"
  ( cd "$SMOKE" && git init -q && echo "ping" > in.txt && git add in.txt && git -c user.name=smoke -c user.email=smoke@example.invalid commit -qm init )
  codex_args "$SMOKE"
  echo "Codex smoke test in $SMOKE (flags: ${CODEX_ARGS[*]})"
  codex exec --cd "$SMOKE" "${CODEX_ARGS[@]}" \
    "Read in.txt. Create out.txt containing exactly its content. Run 'dotnet --version' and write the output to dotnet.txt. Then run: git add out.txt dotnet.txt && git -c user.name=smoke -c user.email=smoke@example.invalid commit -m smoke. Stop." \
    < /dev/null > "$SMOKE.log" 2>&1 || true   # codex exec waits on stdin when it is not a TTY
  pass() { printf '  [ok]   %s\n' "$1"; }
  fail() { printf '  [FAIL] %s\n' "$1"; ok=1; }
  [ "$(tr -d '\015' < "$SMOKE/out.txt" 2>/dev/null)" = "ping" ] && pass "read + write file" || fail "read + write file"
  [ -s "$SMOKE/dotnet.txt" ] && pass "run dotnet" || fail "run dotnet"
  [ "$(git -C "$SMOKE" log --oneline 2>/dev/null | wc -l)" -ge 2 ] && pass "git commit" || fail "git commit"
  echo "  log: $SMOKE.log"
  [ "$ok" -eq 0 ] || echo "Codex cannot work as a worker here: assign its packages to Claude workers (docs/work-packages/README.md, fallback)."
fi
exit "$ok"
