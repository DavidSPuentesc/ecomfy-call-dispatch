# WP7 — Scenario and concurrency tests

Owner: Claude worker (reviewed by Codex). Branch `wp/7-scenarios`. Owns: `tests/Dispatch.Integration.Tests/Scenarios/**`, `tests/Dispatch.Integration.Tests/Concurrency/**`.

## Goal
Prove the six mandatory scenarios end to end through the application (API + Postgres), deterministically.

## Scope (one test class per scenario, named after the scenario)
1. Simultaneous accept: through HTTP with a barrier; assert one 200 and N-1 `ALREADY_TAKEN`, then SQL invariants.
2. High concurrency: 500 calls through the use cases with a seeded bot set; assert zero violations; this is a test version of the load (the numbers come from the simulator, not from here).
3. Disconnect: before accept (offer expires, others can win) and right after accept (assignment kept, agent flagged stale; reaper closes as `FAILED` after the grace period with `FakeClock` only if the reaper was implemented, see cut order in `README.md`).
4. Latency: assert the timestamp points t0-t7 exist, are monotonic per call, and are queryable for percentiles.
5. Duplicate webhooks: sequential and 10 concurrent identical events create exactly one call and one set of offers.
6. No agents: ends as `NO_AGENT_AVAILABLE` with an event and a metric increment.
- `InvariantChecker` helper with the SQL checks from `docs/03-test-plan.md`, used by every test.

## Acceptance
- Each test passes 50 consecutive runs (`scripts/verify.sh --repeat 50 --filter Scenarios`).
- Race test: 200 iterations, 3 to 10 agents. Mutation check documented in the report.
- No `Sleep`/`Delay`; time via `FakeClock`; barriers for overlap.

## Out of scope
Fixing product code. Found bugs go to the report under `## Requests` with a failing test attached.
