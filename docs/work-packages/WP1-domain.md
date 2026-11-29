# WP1 — Domain state machine

Owner: Codex. Branch `wp/1-domain`. Owns: `src/Dispatch.Domain/**`, `tests/Dispatch.Domain.Tests/**`.

## Goal
Pure, deterministic domain rules: valid state transitions and eligibility, no I/O, no clock, no dependencies.

## Scope
- Implement `CallStateMachine`, `OfferStateMachine`, `AgentStateMachine` per the transition table in `docs/01-architecture.md` section 3, returning a result type (`Allowed`/`Rejected(reason)`) instead of throwing for expected rejections.
- Eligibility rule: `IsEligible(agent, call)` = status `AVAILABLE` and campaign matches and product matches.
- Lifecycle helpers: `RingDeadline(receivedAt, timeout)`, `IsExpired(call, now)`.
- Domain events as immutable records used for `call_events.type` (string constants in one place).

## Acceptance
- Unit tests cover every row of the transition table (valid and invalid) and eligibility edge cases (wrong campaign, wrong product, `BUSY`, `OFFLINE`).
- Tests: `call_state_machine_rejects_invalid_transitions`, `ring_all_selects_only_eligible_by_campaign_product_and_status`, `agent_returns_available_when_call_completes`.
- `scripts/verify.sh` green; no reference to any other project.

## Out of scope
SQL, HTTP, DI, persistence of any kind.
