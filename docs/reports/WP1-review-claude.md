Reviewed commit: 4186b17

Verdict: APPROVE (code-reviewer subagent; Codex-written package reviewed by Claude). Domain tests 16/16 green.

Blockers: none. Only WP1 paths touched; all 7 transition rows plus the full invalid matrix covered; required test names present; no I/O or clock; expiry `<=` at ring_expires_at tested at -1 tick, exact, +1 tick.

Non-blocking:
- WP1-report.md still says BLOCKED_ENV / no commit: the orchestrator built and committed outside the Codex sandbox.
- `agent_returns_available_when_call_completes` checks rules only; the persisted release is tested in WP2.

holdsCall: agreed with the worker. Manual changes never release a held call; the system clears current_call_id, then validates with holdsCall:false.

Evaluator question: "Why isn't the heartbeat part of IsEligible?" Answer: it depends on time, so SQL enforces it after the locks, with @now from IClock.
