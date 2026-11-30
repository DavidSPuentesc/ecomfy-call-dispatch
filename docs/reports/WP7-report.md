Status: VERIFIED

# WP7 — Scenario and concurrency tests (report)

Branch `wp/7-scenarios`, started at `04c2a95`. Worker: Claude.

## What I did

Six mandatory scenarios automated end to end through the real application (`PgApiFactory`: Program.cs wiring, real use
cases, Postgres repositories, SSE hub) on the shared Testcontainers Postgres. Time only moves through `FakeClock`, the
sweeps run by hand (`SweeperService.TickAsync`), overlap is forced with barriers. No `Sleep`/`Delay`.

| Scenario | Test (class) | What it proves |
|---|---|---|
| 1 Simultaneous accept | `SimultaneousAcceptScenario.three_agents_accept_simultaneously_exactly_one_wins` | 200 iterations, 3..10 agents, HTTP accepts released by a `Barrier`: exactly one 200, the rest 409 `ALREADY_TAKEN`; SQL single-winner check + `InvariantChecker` each iteration; 0 transaction retries |
| 2 High concurrency | `HighConcurrencyScenario.five_hundred_calls_with_seeded_bots_leave_zero_violations` | 500 calls (50 waves of 10 simultaneous calls), 50 agents, bots seeded with `Random(42)`: 70 % accept, 15 % reject, 15 % ignore, 10 % of calls hung up by the caller, all racing. Every loss is one of `ALREADY_TAKEN`/`CALL_EXPIRED`/`OFFER_NOT_PENDING`; all 500 calls end in a terminal state; every won call is `COMPLETED`; zero invariant violations; 0 retries |
| 3 Disconnect before accept | `DisconnectScenario.agent_disconnect_before_accept_offer_expires_and_others_can_win` | 16 s without heartbeat -> sweep puts the agent `OFFLINE`, its offer `EXPIRED`, its late accept gets 409 `AGENT_NOT_AVAILABLE`, the live agent wins |
| 3 Disconnect after accept | `DisconnectScenario.disconnect_after_accept_keeps_assignment_and_marks_agent_stale` | past the TTL the call stays `ASSIGNED`, the agent `BUSY`, `staleAgents` +1; past the 60 s grace the reaper closes it `FAILED` (`agent_lost`), agent `OFFLINE`, `staleAgents` back |
| 4 Latency | `LatencyScenario.latency_points_t0_to_t7_exist_are_monotonic_and_feed_percentiles` | with an SSE agent client connected: t0..t7 exist once each, are monotonic, the 1 s steps of the clock show up exactly; a `percentile_cont` query over them works; `assignmentMs` = 2000; metrics expose `p95AssignmentMs` |
| 5 Duplicate webhooks | `DuplicateWebhookScenario.duplicate_webhook_sequential_creates_one_call`, `..._concurrent_x10_creates_one_call` | 201 then 200 `duplicate: true` with the same `callId`; 10 simultaneous identical webhooks: one 201, nine 200, one call row, one set of offers, one `offers.created` |
| 6 No agents | `NoAgentsScenario.no_eligible_agents_ends_as_NO_AGENT_AVAILABLE_with_event` | with three near misses (offline, wrong product, other campaign): 201 `NO_AGENT_AVAILABLE`, `end_reason = no_agent`, no offers, `call.no_agent` event, `noAgent` metric +1 |

`InvariantChecker` (`Scenarios/InvariantChecker.cs`): the SQL checks of `docs/03-test-plan.md` (at most one ACCEPTED offer
per call; at most one ASSIGNED call per agent; a won call has exactly one ACCEPTED offer and it is the winner's, an unwon
call has none; ASSIGNED call <-> agent `current_call_id` both ways, so no terminal call stays held; no PENDING offer on a
non-RINGING call; state-change event timestamps never go back in time within a call). Scoped to one campaign so tests
never trip on each other's rows. Used by every scenario and both new races. `InvariantCheckerTests` breaks a clean state
by hand and proves three of the checks fire.

The two races deferred by the WP2 audit (`Concurrency/SweepRaceTests.cs`), forced in both orders with a control
connection holding the agent row and `Persistence.Concurrency.WaitForLockWaitersAsync` (reused, not copied):

- `complete_races_reaper_exactly_one_end`: complete first -> `COMPLETED`, agent `AVAILABLE`, reaper reaps nothing;
  reaper first -> `FAILED`, agent `OFFLINE`, the late complete is an idempotent `Changed = false`. Exactly one
  `call.completed`/`call.failed` event in each order.
- `offline_sweep_races_accept_both_orders`: accept first -> `ASSIGNED`, the sweep re-checks under the lock, sees `BUSY`
  and skips; sweep first -> `OFFLINE` + offer `EXPIRED`, the waiting accept re-reads the row and gets
  `AGENT_NOT_AVAILABLE`, the other agent can still win.
- Both assert `TransactionRetries == 0` (both sides take the agent lock first, so a deadlock is impossible) and run the
  `InvariantChecker`.

## Files touched (all inside WP7 ownership)

- `tests/Dispatch.Integration.Tests/Scenarios/InvariantChecker.cs`, `InvariantCheckerTests.cs`, `ScenarioHost.cs`
- `tests/Dispatch.Integration.Tests/Scenarios/SimultaneousAcceptScenario.cs`, `HighConcurrencyScenario.cs`,
  `DisconnectScenario.cs`, `LatencyScenario.cs`, `DuplicateWebhookScenario.cs`, `NoAgentsScenario.cs`
- `tests/Dispatch.Integration.Tests/Concurrency/SweepRaceTests.cs`
- `docs/reports/WP7-report.md`

Reused without editing: `PgFixture`/`World`/`Concurrency` (Persistence), `PgApiFactory`, `SseReader`, `TestData` (Api).

## How to run

```
bash scripts/verify.sh                                     # everything
bash scripts/verify.sh --filter "FullyQualifiedName~Scenarios"
bash scripts/verify.sh --repeat 50 --filter "FullyQualifiedName~Scenarios|FullyQualifiedName~Integration.Tests.Concurrency"
bash scripts/verify.sh --race                              # now runs both the repository and the HTTP 200-iteration race
```

## Checks run (Windows 11, Docker Desktop, Testcontainers postgres:16)

- `bash scripts/verify.sh` (full, with Docker) on `fbeca05`: build 0 warnings; Domain 12, Application 18, Simulator 16,
  Integration 79 passed + 1 skipped (the attached failing test, see R1). `verify OK`. Integration run 1 min 8 s.
- `bash scripts/verify.sh --repeat 50 --filter "FullyQualifiedName~Scenarios|FullyQualifiedName~Integration.Tests.Concurrency"`:
  **50 of 50 runs green** (each run: 11 passed, 1 skipped = R1; 0 failed), `verify OK`, about 30 s per run.
- The 30 s are mostly the 200-iteration HTTP race and the 500-call scenario.

## Checks not run

- Mutation check (remove `and status = 'RINGING' and assigned_agent_id is null` from accept step 2): **not run by me**,
  because it means editing `src/Dispatch.Infrastructure/Postgres/PgCallRepository.cs`, outside WP7. WP2 already proved
  it at the repository level. Expected effect on the WP7 tests, from reading the code: still exactly one winner (the
  loser's offer is already `CANCELLED`, so step 4 returns 0 rows and everything rolls back), but
  `SimultaneousAcceptScenario.three_agents_accept_simultaneously_exactly_one_wins` fails, because losers get
  409 `OFFER_NOT_PENDING` instead of `ALREADY_TAKEN`, the same way `losers_receive_ALREADY_TAKEN` fails. To rehearse
  it: apply the mutation on a scratch branch, run `bash scripts/verify.sh --race`, revert.

## Assumptions

- The 200-iteration scenario-1 test keeps the test-plan name, so `verify.sh --race` (filter
  `three_agents_accept_simultaneously`) now runs the repository and the HTTP versions (about 2x the time).
- Scenario 2 seeds agents and campaigns straight through the repositories and drives calls through the use cases
  resolved from the app's DI (the package says "through the use cases"); the other scenarios go through HTTP.
- The monotonic-timestamp invariant skips the events written outside the state transaction or stamped before the locks
  (`offer.sent`, `offer.delivered`, `accept.received`, `assigned.emitted`, `claim.lost`). Their order is asserted directly
  in scenario 4.
- `offline_sweep_races_accept_both_orders` uses two `FakeClock`s, accept at T+10 s and sweeper at T+16 s. They stand for
  two moments on one timeline: the accept read its clock first but reaches the agent lock second. One `FakeClock` cannot
  model this because it never moves backwards. Afterwards the world clock is moved forward to the sweeper's moment.
- t6 is checked through `call.assigned`, which the claim transaction writes, until `claim.committed` exists (R1).

## Known limits

- Scenario 2 checks correctness only. Throughput and latency numbers come from the simulator (`load`), as the package says.
- Within a 500-call run the outcomes depend on the races, so only the invariants and the terminal states are asserted
  (the bot decisions themselves are fixed by the seed).
- `InvariantCheckerTests` leaves a deliberately corrupted campaign in the per-run test database. All other checks are
  campaign-scoped and the container is thrown away after the run, so nothing else sees it.
- Adding the `Dispatch.Integration.Tests.Concurrency` namespace (folder required by AGENTS.md) hides the
  `Persistence.Concurrency` helper class from code in sibling namespaces: Scenarios/Api code must write
  `Persistence.Concurrency.RaceAsync`. Harmless, but whoever adds tests next should know.

## Requests

- **R1 (bug, contract gap): t6 `claim.committed` is never written.** `docs/01-architecture.md` section 7 lists
  `t6 claim.committed`, "after the claim commit". `EventTypes.ClaimCommitted` exists, but no code writes it (grep
  `src/`: only the constant). Failing test attached, skipped so `main` stays green:
  `LatencyScenario.claim_committed_t6_is_recorded_after_the_claim` (remove the `Skip` to see it fail with
  `Expected 1, Actual 0`). Suggested fix (WP3 `AcceptOffer`, or WP2): after a successful commit, append
  `new DomainEvent(EventTypes.ClaimCommitted, callId, agentId, clock.UtcNow)` through
  `ICallRepository.AppendEventsAsync`, the same way `offer.sent` is written. Then un-skip the test and add
  `ClaimCommitted` to `points` in `latency_points_t0_to_t7_...` (between `AcceptReceived` and `AssignedEmitted`), and to
  `InvariantChecker.MeasurementEvents`.
- **R2 (decision, low priority): the accept's presence cutoff is read before the agent lock.**
  `PgCallRepository.AcceptOfferAsync` computes `cutoff = clock.UtcNow - HeartbeatTtl` before
  `select ... for no key update`; only `@now` is read after the lock. Result (shown by order 1 of
  `offline_sweep_races_accept_both_orders`): an accept that started while the agent was fresh still wins even if the
  agent passed the TTL while the accept waited for the lock. I think this is acceptable (the click came in time, and the
  ring expiry *is* re-checked with a fresh clock), but it does not match the "read time after the locks" rule word for
  word. Options: (a) keep it and add one line to `docs/01-architecture.md` section 5; (b) re-check `last_seen_at`
  against a post-lock clock. If (b), order 1 of that test must change to expect `AGENT_NOT_AVAILABLE`.

## AI usage notes

- All test code and this report were generated by Claude (WP7 worker) from the package, the test plan, the WP2 fixtures
  and a read of the repository SQL.
- Corrected during the work: (1) the first draft of the invariant query mixed `AND`/`OR` without grouping; I rewrote it
  as two plain queries. (2) My new `Concurrency` namespace hid the `Concurrency` helper class, so the calls are now
  qualified. (3) The first run of `offline_sweep_races_accept_both_orders` failed the monotonic-events check: the
  follow-up accept used the world clock (T+10) after the sweeper had written at T+16. The cause was the two-clock setup
  in the test, not product code, so the test now moves the world clock forward before that accept. (4) I first planned
  the 500-call scenario with a `Barrier` for 50 contenders, then switched to an async gate (`TaskCompletionSource`)
  because blocking 50 pool threads would starve the thread pool.
- Not checked by hand: the mutation check (see "Checks not run").
