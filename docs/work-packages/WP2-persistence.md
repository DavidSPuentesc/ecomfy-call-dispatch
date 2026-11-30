# WP2 — Persistence and atomic claim

Owner: orchestrator (critical path, hand-reviewed). Branch `wp/2-persistence`. Owns: `src/Dispatch.Infrastructure/Postgres/**`, `tests/Dispatch.Integration.Tests/Persistence/**`.

## Goal
Implement `ICallRepository` and `IAgentRepository` with explicit SQL, plus the migrator. This is where uniqueness is guaranteed.

## Scope
- `Migrator`: applies embedded `db/migrations/*.sql` in order, records them in `schema_migrations`, idempotent.
- `NpgsqlConnectionFactory` (pool size configurable via connection string).
- Repository methods with one transaction each: `ReceiveCall` (insert with `ON CONFLICT DO NOTHING RETURNING`, eligibility query, batch offers, events), `AcceptOffer` (exact sequence in `docs/01-architecture.md` section 4), `RejectOffer`, `Hangup`, `ExpireRinging`, `CompleteCall`, `Heartbeat`, `ReapStaleAgents`, `GetSnapshot`, `GetMetrics`.
- Map zero-row updates to the precise error codes of `docs/02-contracts.md`.
- `AddPostgresInfrastructure` DI extension.

## Acceptance (tests first, real Postgres via Testcontainers)
- `three_agents_accept_simultaneously_exactly_one_wins` with a barrier, 3 to 10 agents, 200 iterations.
- `agent_cannot_win_two_calls_concurrently`, `duplicate_webhook_concurrent_x10_creates_one_call`, `late_accept_after_expiry_is_rejected`, `hangup_races_accept_exactly_one_outcome`, `db_rejects_second_assigned_call_for_same_agent`, `db_rejects_second_winner_for_same_call`.
- Lock-order tests from `docs/03-test-plan.md` ("Carreras de locks"), each forcing both orders with a held transaction and `pg_blocking_pids`.
- `40P01`/`40001` retry wrapper around every repository transaction (max 3, then `RETRY_EXHAUSTED`), with a counter exposed in `GetMetrics`.
- Mutation check recorded in the report, with the actual output: removing `status = 'RINGING' AND assigned_agent_id IS NULL` from accept step 2 keeps one winner but makes `losers_receive_ALREADY_TAKEN` fail (`OFFER_NOT_PENDING`). If the real result differs, report it and tell the orchestrator before the defense script relies on it.
- All timestamps come from `IClock` parameters.

## Out of scope
Business orchestration (that is WP3), HTTP, SSE.
