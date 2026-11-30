Reviewed commit: bf54dd0

Verdict: CHANGES REQUIRED (code-reviewer subagent).

Blockers:
1. SweeperService.cs:18-24: RunAsync dies on the first repository exception (expiry and reaper stop silently) and the `_lastSweep` check (:11) duplicates the PeriodicTimer, so jitter skips ticks. Fix: remove RunAsync and `_lastSweep`; TickAsync runs expiry then the agent sweeps; the WP4 hosted service owns the timer, catches and logs, keeps running.
2. ReceiveCall.cs:17-23: offer.created is only published after GetCallAsync(..., CancellationToken.None) succeeds; if that read fails the call is RINGING but no agent is offered, and a provider retry is a duplicate. Fix: publish offer.created per offered agent first (from command + result), then read for dashboard events; pass ct.

Non-blocking: call.no_agent should use the call's EndedAt, not publish time; redundant `if` in AckOffer/CreateCampaign/RecordHeartbeat; add a test of the accept fan-out (call.assigned to both streams, call.taken to each loser, offer.cancelled for the winner's other offers); fake `End` returns AgentId even when no agent was freed.

Evaluator question: "What proves events never go out for a rolled-back transaction?" Answer: use cases publish only after the repository returns success; events_are_published_only_after_successful_commit and failed_transaction_publishes_nothing_and_preserves_error.
