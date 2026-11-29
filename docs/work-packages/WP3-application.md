# WP3 — Application use cases

Owner: Codex. Branch `wp/3-application`. Owns: `src/Dispatch.Application/**`, `tests/Dispatch.Application.Tests/**`.

## Goal
Use cases that orchestrate domain rules through ports. No SQL, no HTTP, no provider SDKs.

## Scope
- One class per use case: `ReceiveCall`, `AcceptOffer`, `RejectOffer`, `HangupCall`, `CompleteCall`, `ExpireRinging` (called by a sweeper), `ReapStaleAgents`, `SetAgentStatus`, `RegisterAgent`, `CreateCampaign`, `RecordHeartbeat`, `AckOffer`.
- Each use case: validate input, call the repository (which owns the atomic transaction), publish events through `IEventPublisher` **after** a successful commit, return a typed result (success or error code).
- `SweeperService` (hosted-service-friendly, but no ASP.NET dependency): runs expiry and reaper on `IClock`, interval from options.
- Fakes in `tests/Dispatch.Application.Tests/Support/`: `FakeClock`, in-memory repositories honoring the same state rules, `RecordingEventPublisher`.

## Acceptance
- Tests: `ring_timeout_marks_unanswered_after_30s_fake_clock`, `caller_hangup_while_ringing_cancels_all_offers`, `no_eligible_agents_ends_as_NO_AGENT_AVAILABLE_with_event`, `events_are_published_only_after_successful_commit`, duplicate event returns the existing call without publishing offers.
- No test uses `Sleep`/`Delay`. `scripts/verify.sh` green.

## Out of scope
Atomic SQL (WP2), HTTP/SSE (WP4).
