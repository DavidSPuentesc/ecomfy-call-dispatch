# WP4 — API, realtime and telephony adapter

Owner: Codex. Branch `wp/4-api`. Owns: `src/Dispatch.Api/**`, `src/Dispatch.Infrastructure/Realtime/**`, `src/Dispatch.Infrastructure/Telephony/**`, `tests/Dispatch.Integration.Tests/Api/**`.

## Goal
Expose the contracts in `docs/02-contracts.md` exactly, with SSE streams and the simulated provider adapter.

## Scope
- Minimal API endpoints for every route and error code in the contracts; validation errors -> 400; domain/use-case errors -> the mapped 409/404 with `{ error: { code, message } }`.
- Webhook endpoint `/api/webhooks/telephony/{provider}` with `IProviderEventMapper` (`SimulatedEventMapper` now; structure ready for Twilio/Telnyx mappers). Duplicate -> 200 + `duplicate: true`.
- `SseHub` in `Realtime/`: bounded `Channel<T>` per subscriber, snapshot first, `: ping` every 15 s, drop slow subscribers, `metrics.tick` coalesced every ~500 ms. Implement `IEventPublisher`.
- `SimulatedProvider : ITelephonyProvider` (records calls; configurable simulated connect time).
- Hosted service wiring for the sweeper from WP3 (interval from `Dispatch:SweepIntervalMs`).
- `AddRealtime`, `AddTelephony` DI extensions and the composition root in `Program.cs`.
- Dev-only race toggle: `Dispatch:Demo:ArtificialClaimDelayMs` (default 0) used by `demo-race`; it must be impossible to enable in `Production` environment.

## Acceptance
- `WebApplicationFactory` tests for each endpoint using in-memory fakes from WP3 until WP2 is merged, then rerun against Postgres.
- `sse_three_agent_clients_accept_one_gets_assigned_two_get_taken` passes once WP2 and WP3 are integrated.
- OpenAPI/route list printed in the report; `scripts/verify.sh` green.

## Out of scope
SQL, state-machine rules, UI.
