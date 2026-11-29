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
- Mutation check recorded in the report: removing the `status = 'RINGING'` guard makes the race test fail.
- All timestamps come from `IClock` parameters.

## Out of scope
Business orchestration (that is WP3), HTTP, SSE.
