Status: VERIFIED

Written by the orchestrator (Claude). `scripts/verify.sh` (full, Docker + Testcontainers) green: 17/17 integration tests in ~31 s.

## What was built

`src/Dispatch.Infrastructure/Postgres/`:
- `PostgresDb`: data source + `InTransactionAsync` (one READ COMMITTED transaction; commit on success, rollback on a business error; `40P01`/`40001` retries the whole transaction, 3 attempts, then `RETRY_EXHAUSTED`; counter `TransactionRetries`).
- `Migrator` + `MigrationHostedService`: embedded `db/migrations/*.sql` in name order, `schema_migrations`, advisory lock against concurrent migrators.
- `PgCallRepository`: receive (ON CONFLICT idempotency, `FOR SHARE` candidates), accept (sections 4 steps 1-7), reject, ack, hangup (CAS on RINGING, assigned branch in a new transaction), complete (agent / provider), expiry sweep, read models, metrics.
- `PgAgentRepository`: campaigns, register, list, manual status (expires pending offers when leaving AVAILABLE), heartbeat (`GREATEST`), offline sweep and reaper (one transaction per agent/call, staleness re-checked under the lock with a fresh clock).
- `Shared`: ordered offer closing (`SELECT ... ORDER BY id FOR UPDATE` then update + events in one CTE), and the "end an ASSIGNED call" transaction used by complete, hangup-after-assign and reaper.
- `AddPostgresInfrastructure`.

## Decisions to know for the defense

1. **Agents are locked `FOR NO KEY UPDATE`, not `FOR UPDATE`** (doc section 4 says `FOR UPDATE`). Inserting into `call_events`/`call_offers` runs an FK check that takes `KEY SHARE` on the agent row; `FOR UPDATE` conflicts with `KEY SHARE`, `FOR NO KEY UPDATE` does not. With `FOR UPDATE`, a reject (holds offer row, inserts event -> KEY SHARE on agent) and an accept by the same agent (holds agent, waits on that offer row) deadlock. `FOR NO KEY UPDATE` still conflicts with `FOR SHARE` (receive) and with other claims, so the serialization we rely on is unchanged.
2. `accept.received` is written before the cancellations so the event log reads in causal order; `call.assigned` is last.
3. Losers with `ALREADY_TAKEN` get a `claim.lost` row in `call_events` after the rollback (feeds `lostClaims`). Not a state change.
4. `@now` is read after the agent lock in accept, after the agent lock in end-assigned, and re-read under lock in the sweeps. The heartbeat cutoff of step 1 is computed just before the lock.
5. Agent status changes are not stored in `call_events` (its `call_id` is NOT NULL); they are published over SSE by the use case.

## Tests (tests/Dispatch.Integration.Tests/Persistence)

`three_agents_accept_simultaneously_exactly_one_wins` (200 iterations, 3-10 agents, Barrier, SQL check after each), `losers_receive_ALREADY_TAKEN` (50), `agent_cannot_win_two_calls_concurrently` (50), `duplicate_webhook_sequential_creates_one_call`, `duplicate_webhook_concurrent_x10_creates_one_call`, `late_accept_after_expiry_is_rejected`, `losers_are_logged_as_lost_claims`, `stale_complete_does_not_free_agent_on_new_call`, `retry_wrapper_retries_deadlocks_then_returns_RETRY_EXHAUSTED`, `db_rejects_second_assigned_call_for_same_agent`, `db_rejects_second_winner_for_same_call`, and the forced-order tests `accept_waiting_on_lock_rechecks_expiry_with_fresh_clock`, `hangup_races_accept_exactly_one_outcome` (both orders), `crossed_accepts_on_two_calls_finish_without_deadlock` (50, asserts zero retries), `receive_call_never_offers_to_agent_that_went_busy_or_offline` (both orders), `heartbeat_vs_reaper_both_orders`, `reaper_fails_call_of_silent_agent_after_grace`.

Forced order technique: a control connection holds the row lock; operations are started one by one and the test waits until `pg_stat_activity` shows N repository connections (tagged `Application Name=dispatch-repo`) waiting on a lock; then it releases. Gotcha found: `pg_stat_activity` is snapshotted per transaction, so the poller calls `pg_stat_clear_snapshot()` every time.

Isolation: each test `World` has a FakeClock that starts one day earlier than the previous world, so global sweeps never treat other tests' rows as stale.

## Mutation check (real output, 2026-11-29)

Removed `status = 'RINGING' and assigned_agent_id is null and` from accept step 2, ran the race tests, reverted:

```
Correctas three_agents_accept_simultaneously_exactly_one_wins [31 s]
Correctas agent_cannot_win_two_calls_concurrently [2 s]
Con error losers_receive_ALREADY_TAKEN
     Expected: "ALREADY_TAKEN"
     Actual:   "OFFER_NOT_PENDING"
```

Matches `docs/03-test-plan.md`: still one winner (the loser's offer was already cancelled by the winner, so step 4 finds nothing), but losers get the wrong code. Safe to rehearse in `/defense`.

## Known limits

- The expiry sweep updates every expired call in one transaction (fine for 500 calls; batch with `LIMIT` if it ever grows).
- `AppendEventsAsync` inserts row by row (Dapper list). Used only for post-commit measurement events.
- Metrics are computed with one SQL query over all rows; no caching.

## Requests

1. `docs/01-architecture.md` section 4 and 5: replace `FOR UPDATE` on `agents` with `FOR NO KEY UPDATE` and add the one-line reason (decision 1).
2. `src/Dispatch.Domain/DomainEvents.cs`: add `ClaimLost = "claim.lost"` (WP2 uses a local constant until then).

## AI usage notes

All code and tests written by the orchestrator (Claude Opus). Corrections made during the work: Dapper positional records failed to materialize (switched private rows to classes + `MatchNamesWithUnderscores`); an interpolated raw string with `{}` failed to compile; first lock-order runs timed out because of the `pg_stat_activity` snapshot and because global sweeps saw other tests' rows (fixed in the fixture, not in production code); `late_accept` test forgot that advancing 30 s also expires the heartbeat. The FOR NO KEY UPDATE deadlock was found by reasoning before writing the tests, not by a failing test.

## Audit round (concurrency-auditor on 28d2f9c, CHANGES REQUIRED) and fixes

- F1 fixed: the expiry sweep locked calls `FOR UPDATE`; FK checks from `call_events` inserts take `KEY SHARE` on the call, so reject vs sweep and accept-on-another-call vs sweep could deadlock (saved only by the retry). Now `FOR NO KEY UPDATE`, same reason as decision 1. **Evidence:** with `FOR UPDATE` restored, `expiry_sweep_races_reject_without_deadlock` fails with `TransactionRetries` Expected 0, Actual 1 (a real `40P01`); with the fix it passes 50/50.
- F2 fixed: accept step 6 now has its expected-state `WHERE` (`status = 'AVAILABLE' and current_call_id is null`) and asserts exactly one row.
- F3 fixed: `WaitForLockWaitersAsync` counts only the wait queue behind the holder (`pg_blocking_pids` chain via a recursive CTE), so tests in other collections cannot satisfy the count.
- New race tests asserting zero retries: `expiry_sweep_races_reject_without_deadlock`, `expiry_sweep_races_accept_on_other_call_without_deadlock`, `reject_races_accept_by_same_agent_without_deadlock` (50 iterations each).
- Not done (left for WP7): `complete_races_reaper_exactly_one_end`, `offline_sweep_races_accept_both_orders`.
- Residual risks for the README (from the audit): a hangup that arrives before the receive transaction commits gets NOT_FOUND and the call rings until timeout; an SSE event is lost if the process dies between commit and publish (clients resync from the snapshot); `claim.lost` is written outside the claim transaction.

`scripts/verify.sh` full: 20/20 integration tests green (about 3 min, dominated by the 200-iteration race).
