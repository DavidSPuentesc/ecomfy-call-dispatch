Status: VERIFIED

Written by the orchestrator (2026-11-30). Hardening pass on `main` at 594d126.

## Checks run

- `scripts/verify.sh` (full, Docker): Domain 16, Application 18, Simulator 12, Integration 80 = **126/126**; web build OK.
- `scripts/verify.sh --race --repeat 3`: both 200-iteration races (repository and HTTP) green **3/3**.
- `check-invariants` after a 500-call load: 0 violations in all three runs (`docs/load/2026-11-30/`).
- Secrets: only `.env.example` is tracked; no key/token/password literals besides the local dev password `dispatch_dev`.
- `git grep TODO|FIXME|HACK|XXX` in src, tools, tests, web/src, db: none. No `Thread.Sleep`/`Task.Delay` in tests.
  Wall clock only in `SystemClock` (the IClock adapter).
- `dotnet list package --vulnerable --include-transitive`: none. `npm audit --omit=dev`: 0 vulnerabilities.
- History: 82 commits on main, all Conventional Commits, no AI attribution lines.
- Cross-model review of the claim path: not possible (Codex sandbox, see docs/ai-usage.md). The claim path and the
  sweeper were audited by the `concurrency-auditor` subagent on WP2 (F1-F3 fixed) and again on WP7 (no product bug).

## Change

- `Microsoft.AspNetCore.Mvc.Testing` pinned to `10.0.15` (was the floating `10.*`) in the csproj and `scripts/bootstrap.sh`.

## Mutation demo (real output, 2026-11-30, rehearsal for /defense)

Removed `status = 'RINGING' and assigned_agent_id is null and` from accept step 2 (`PgCallRepository.cs:113`), ran
`verify.sh --filter "three_agents_accept_simultaneously|losers_receive_ALREADY_TAKEN|five_hundred_calls"`, restored the file:

```
Con error ClaimTests.losers_receive_ALREADY_TAKEN                 Expected "ALREADY_TAKEN"  Actual "OFFER_NOT_PENDING"
Con error SimultaneousAcceptScenario.three_agents_accept_...      Expected (Conflict, "ALREADY_TAKEN")  Actual (Conflict, "OFFER_NOT_PENDING")
Superado  ClaimTests.three_agents_accept_simultaneously_exactly_one_wins (repository, still one winner)
Superado  HighConcurrencyScenario.five_hundred_calls_... (its loss list accepts OFFER_NOT_PENDING)
```

What to say: the guard is one of three layers. Without it there is still exactly one winner (the winner already
cancelled the other offers, and `ux_agents_current_call` / the accepted-offer index back it up), but losers get the
wrong reason, and the tests catch it. Never promise a live double winner.

## Still open (owner)

- Clean-machine run of README section 3; look at the dashboard live (`Dashboard shows mandatory metrics live`).
- `/defense` rehearsal.
- Final tag after both.
