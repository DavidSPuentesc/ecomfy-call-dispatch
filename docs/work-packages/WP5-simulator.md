# WP5 — Simulator and load runner

Owner: Codex. Branch `wp/5-simulator`. Owns: `tools/Dispatch.Simulator/**`.

## Goal
A console tool that drives the system only through its public HTTP/SSE contracts (it must work against any deployment), with deterministic behavior for tests and demos.

## Commands
```
simulate     --agents 20 --rate 5/s --duration 60 --seed 42       # live demo traffic with agent bots
load         --calls 500 --agents 50 --seed 42 [--warmup 50] [--ramp 500,1000,2000,5000] [--base-url http://localhost:5000]
demo-race    --agents 3                                            # 3 manual-style agents accept one call through a barrier
check-invariants                                                   # runs SQL checks (needs connection string) and exits non-zero on violations
```

## Scope
- Agent bots: each registers (or reuses) an agent, heartbeats, listens to its SSE stream and decides using a profile. Profiles: `fast` (100-500 ms, accepts), `slow` (5-10 s), `selective` (rejects some), `unstable` (drops connection), `manual` (skipped, controlled by the panel). Randomness only through a seeded RNG; the seed is printed.
- Chaos flags: `--dup-webhook-rate`, `--disconnect-rate`, `--notify-jitter-ms`.
- Load runner: sends calls via the webhook, measures per-call assignment latency from timestamps returned by the API/stream, and prints p50/p95/p99, throughput, offers per call, error count, duplicate assignments (via `check-invariants`), connection pool hints, and the machine (CPU/RAM). `--warmup` calls are discarded. Output as a table and as JSON (`--json out.json`) for the README.
- Scenarios for 500 calls: 500 calls / 500 agents (base) and 500 calls / 50 agents (saturation).
- Clock: bots use a monotonic stopwatch; no `Thread.Sleep`; delays via `Task.Delay` with the seeded profile (acceptable in the tool, forbidden in tests).

## Acceptance
- `simulator_same_seed_same_decisions` (unit test for the decision function).
- Local run against a running API prints a report and exits 0; `check-invariants` exits 1 if you manually corrupt data.
- README section `## How to run` in the report with exact commands.

## Out of scope
Changing the API; reading the database for anything except `check-invariants`.
