Reviewed commit: 5910023
Verdict: APPROVED (code-reviewer) / APPROVE with minor notes (concurrency-auditor)

code-reviewer: ownership OK; six scenarios really proven (not vacuous); determinism OK; forced orders correct.
Notes: (1) cross-test isolation relies on per-World earlier clocks, undocumented in ScenarioHost; (2) RaceAsync Barrier
timeout returns false silently; (3) InvariantChecker misses BUSY agent with null current_call_id; (4) single-call p95 is
not latency evidence; (5) mutation check still to rehearse; (6) R1 is a real gap.

concurrency-auditor: forced orders verified against the SQL; zero-retry assertions justified; two-clock trick is a fair
model. Findings: (3) the monotonic-timestamp invariant is too strict under overlapping transactions (accept reads @now,
waits on another accept's offer lock, writes an older timestamp with a higher id); same check in
tools/Dispatch.Simulator/Invariants.cs can report false violations on live runs. (4) HighConcurrencyScenario allows
OFFER_NOT_PENDING for accepts, so the mutation demo would still pass it; add "no PENDING offer for a non-AVAILABLE agent".
R2: option (a) keep-and-document is safe (claim steps still guarded; worst case = documented disconnect-after-accept path).
Expiry, hangup and reject also read @now before locks; harmless due to expected-state WHERE; document together.
