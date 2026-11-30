Reviewed commit: 05229ea

Verdict: CHANGES REQUIRED (code-reviewer subagent).

Blockers:
1. SimulatorTests.cs lives in the console app, so dotnet test never runs simulator_same_seed_same_decisions. Orchestrator added tests/Dispatch.Simulator.Tests (owned by WP5, InternalsVisibleTo set, included in verify.sh --unit) in main a094834. WP5: turn it into xunit [Fact]s with plain Assert, delete SimulatorTests.cs and the self-test command, also test the stable hash in Bot.cs:62-64.
2. Runner.cs:98-99: assignedAt - receivedAt includes the bot think time (Decisions.cs:14), so the README p50 would measure the random delay. Fix: also read GET /api/calls/{id}/events and report p50/p95/p99 of server-side segments (call.received -> offers.created / offer.sent, accept.received -> call.assigned); label end-to-end as "includes simulated think time".

Non-blocking: a failed heartbeat throws out of the finally (Bot.cs:38,88) and kills the run; print OSDescription and CPU architecture; throughput includes per-call polling (label says so); report status is stale. check-invariants covers every item of the test plan.

Evaluator question: "Your p50 is 300 ms. Is that your system?" Answer: no, it includes simulated think time; server cost is reported separately from call_events.
