# AGENTS.md — Ecomfy Call Dispatch (shared rules for every agent)

Read this file fully before touching anything. Codex reads it automatically; Claude Code imports it from `CLAUDE.md`.
Agent-facing files are in English. Deliverable docs (`README.md`, `docs/*`) are in Spanish.

## 1. Objective

Real-time call distribution MVP (technical challenge, Ecomfy). A simulated telephony provider sends an inbound call; the system rings **all eligible and available agents at once** (ring-all); the **first agent who claims it wins**; the rest are cancelled. Correctness under concurrency is the #1 grading criterion, then reproducible automated tests, then everything else.

Source of truth for requirements: `docs/00-brief.md`. Architecture: `docs/01-architecture.md`. API/SSE/webhook contracts: `docs/02-contracts.md`. Tests: `docs/03-test-plan.md`. Work breakdown: `docs/work-packages/`.

## 2. Stack (decided, do not change without an ADR)

- .NET (latest LTS installed locally), ASP.NET Core minimal APIs, C#, nullable enabled, warnings as errors.
- PostgreSQL 16 (single source of truth). Dapper + Npgsql with **raw SQL** for every state transition. No EF Core. No Redis in code.
- Realtime: Server-Sent Events (SSE) out, plain `POST` in. SSE via `text/event-stream` and one `System.Threading.Channels` channel per subscriber.
- Tests: xUnit with plain `Assert` (no assertion library), Testcontainers for PostgreSQL. Dashboard: Vite + React + TypeScript in `web/`.
- Simulator and load runner: .NET console app in `tools/Dispatch.Simulator`.

## 3. Architecture in one paragraph

Modular monolith, four layers, dependencies point inward: `Interfaces (Api)` -> `Application (use cases + ports)` -> `Domain (pure)`; `Infrastructure` implements Application ports. The Domain never references anything else. Ports: `IClock`, `ITelephonyProvider`, `ICallRepository`, `IAgentRepository`, `IEventPublisher`. Telephony providers are adapters behind `ITelephonyProvider` plus a webhook mapper per provider; business logic never sees provider SDK types.

## 4. Business invariants (must hold at all times, enforced in the database)

1. A call has at most one assigned agent.
2. An agent has at most one active (`ASSIGNED`) call.
3. Duplicate provider events are idempotent: `UNIQUE(provider, provider_call_id)`.
4. Only eligible agents (campaign + product + `AVAILABLE`) can receive and accept an offer.
5. Expired, cancelled, or already-taken offers can never be accepted.
6. Every state change appends a row to `call_events` with a timestamp from `IClock`.
7. Uniqueness is guaranteed by the backend/database, never by the frontend.

## 5. Lifecycle defaults (assumptions; documented in `docs/01-architecture.md`)

- Ring timeout: 30 s (`Dispatch:RingTimeoutSeconds`). On expiry: call `UNANSWERED`, offers `EXPIRED`.
- Winner: agent -> `BUSY` with `current_call_id`; returns to `AVAILABLE` when the call completes (`POST /calls/{id}/complete` or provider `call.completed`).
- Caller hangs up while ringing: call `ABANDONED`, all pending offers `CANCELLED`. Hang up after assignment: call `COMPLETED` (`end_reason=caller_hangup`), agent freed.
- No eligible agent: call ends immediately as `NO_AGENT_AVAILABLE` (event + metric). A wait queue is documented as future work.
- Agent disconnect before accepting: heartbeat TTL -> agent `OFFLINE`, pending offers `EXPIRED`. Disconnect after accepting: call stays `ASSIGNED`, agent flagged stale on the dashboard; a reaper closes it as `FAILED` after the grace period.

## 6. Engineering rules (non-negotiable)

- **Atomic claims.** Every state change (accept, receive, reject, hangup, expiry, complete, heartbeat sweep, reaper) = one DB transaction covering the call, the agent, the offers and the events. Lock order for **all** of them: **agent -> call -> offers by ascending `id`**; a transaction that touches several offers locks them first with `SELECT ... ORDER BY id FOR UPDATE`. Every `UPDATE` carries its expected-state `WHERE` clause and the code checks `rowCount`. Zero rows on a claim step means rollback + 409 with the specific code. `40P01`/`40001` means retry the whole transaction (max 3), then 503, never a 409. See `docs/01-architecture.md` sections 4 and 5.
- **Time is injected.** Never call `DateTime.UtcNow`, `DateTimeOffset.UtcNow`, or SQL `now()` for business timestamps. Use `IClock` and pass the value as a SQL parameter. Read `@now` **after** the locks are taken, not at request entry.
- **No `Thread.Sleep` / `Task.Delay` in tests.** Use the fake clock and explicit barriers (`Barrier`/`TaskCompletionSource`). Simulator randomness takes a seed (`--seed`) and prints it.
- **Determinism.** Every test passes 50 consecutive runs. Concurrency tests assert invariants with SQL after the run.
- **Small and explainable.** The owner must be able to explain every line in a 30-40 minute defense. Prefer boring code, clear names, no clever abstractions, no speculative generality.
- **No new dependencies** beyond the packages declared by `scripts/bootstrap.sh` in the `.csproj` files. Need one? Add a request (section 9), do not edit shared files.
- **No real customer data, no secrets in git.** `.env.example` only. No paid telephony integration.
- Comments explain *why*, not *what*. Public API and SQL transitions get a one-line intent comment.

## 7. File ownership (prevents agents overwriting each other)

You may edit **only** the paths of your work package. Anything else: stop and add a request.

| Owner scope | Paths |
|---|---|
| Orchestrator only (frozen after WP0) | `*.sln`, `*.slnx`, `Directory.Build.props`, `Directory.Build.targets`, `global.json`, `docker-compose.yml`, `.editorconfig`, `db/migrations/**`, `docs/00-*`, `docs/01-*`, `docs/02-*`, `docs/03-*`, `docs/STATUS.md`, `docs/work-packages/**`, `AGENTS.md`, `CLAUDE.md`, `.claude/**`, `scripts/**`, all `*.csproj` |
| WP1 Domain | `src/Dispatch.Domain/**`, `tests/Dispatch.Domain.Tests/**` |
| WP2 Persistence | `src/Dispatch.Infrastructure/Postgres/**`, `tests/Dispatch.Integration.Tests/Persistence/**` |
| WP3 Application | `src/Dispatch.Application/**`, `tests/Dispatch.Application.Tests/**` |
| WP4 API + realtime + telephony adapter | `src/Dispatch.Api/**`, `src/Dispatch.Infrastructure/Realtime/**`, `src/Dispatch.Infrastructure/Telephony/**`, `tests/Dispatch.Integration.Tests/Api/**` |
| WP5 Simulator + load | `tools/Dispatch.Simulator/**`, `tests/Dispatch.Simulator.Tests/**` |
| WP6 Dashboard | `web/**` |
| WP7 Scenarios + concurrency tests | `tests/Dispatch.Integration.Tests/Scenarios/**`, `tests/Dispatch.Integration.Tests/Concurrency/**` |
| WP8 Reto 1 document | `docs/reto1/**` |
| WP9 Final docs | `README.md`, `docs/ai-usage.md`, `docs/decisions/**`, `docs/diagrams/**` |
| WP10 Hardening | orchestrator only; may touch any path, each change reviewed like a package |
| Everyone | their own `docs/reports/WP<n>-report.md` |
| Reviewers (`[REVIEWER WP<n>]`) | only `docs/reports/WP<n>-review-<agent>.md` |

"Frozen after WP0" means workers never edit those paths. The orchestrator may still change them in `main` to resolve a request; every such change names the packages it affects and those workers `git merge main`.

## 8. Git rules

- One worktree and one branch per work package: `wp/<n>-<slug>`. Never commit to `main` directly (except the orchestrator).
- Small commits, Conventional Commits, imperative, own words: `feat(domain): add call state machine`, `test(concurrency): three agents accept at once`, `docs(reto1): add provider cost table`. Types: feat, fix, test, docs, refactor, chore.
- Commit after every green step. Never `--force`, never rewrite pushed history, never `git add -A` blindly (check `git status`).
- No AI attribution in commits or PRs: no `Co-Authored-By: Claude`, no "Generated with" lines (owner rule). AI usage is documented in `docs/ai-usage.md` instead.
- Only the orchestrator pushes, and only `main` (plus tags) to `origin` after an integration. Workers never push.
- A branch is "done" only when the orchestrator has run the full `scripts/verify.sh` (with Docker) on it and on the trial merge with `main` (`scripts/integrate.sh` does this before committing the merge).

## 9. Requests to the orchestrator

Need a shared-file change, a new package, a schema change, or a contract change? Do not do it. Append a short entry to `docs/reports/WP<n>-report.md` under `## Requests`, with the exact change you need and why, then continue with what you can do.

## 10. Commands (the only entry points; keep them working)

```
docker compose up -d --wait db     # local Postgres 16
dotnet build -warnaserror
dotnet test                        # all test projects (Testcontainers starts its own Postgres)
scripts/verify.sh                  # build + tests for the current worktree
dotnet run --project src/Dispatch.Api
dotnet run --project tools/Dispatch.Simulator -- load --calls 500 --agents 50 --seed 42
dotnet run --project tools/Dispatch.Simulator -- check-invariants
dotnet run --project tools/Dispatch.Simulator -- demo-race
npm --prefix web run dev
```

Sandboxed workers (Codex `--full-auto`) usually have **no network and no Docker socket**. Dependencies are restored by `scripts/worktree.sh` before you start, so `dotnet build` works offline. If Docker or network is unavailable, verify with `scripts/verify.sh --unit` and say in your report which integration tests you could not run; the orchestrator runs them. Never work around a sandbox restriction by editing files outside your worktree.

## 11. Worker protocol (if your prompt starts with `[WORKER WP<n>]`)

1. Work only in the worktree you were given. Read this file, then `docs/work-packages/WP<n>-*.md`, then the docs it lists.
2. Implement exactly the scope and acceptance criteria. Write tests first for anything concurrent or stateful.
3. Run `scripts/verify.sh` (with the flags your prompt gives). Fix code until green. If a check fails because of the environment (no Docker, no network, sandbox denial), stop retrying it, record the exact error and move on.
4. Write `docs/reports/WP<n>-report.md`. First line: `Status: VERIFIED` (full verify passed), `Status: UNIT_VERIFIED` (unit tests passed, integration not run here) or `Status: BLOCKED_ENV` (a check could not run; say which). Then: what you did, files touched, how to run it, checks not run, assumptions, known limits, requests, and **AI usage notes** (what you generated vs. what needed correction). Only the orchestrator turns a package into "done", after running the full suite.

If your prompt starts with `[REVIEWER WP<n>]`, you are a read-only reviewer: write only your review report, never implement, merge, push or dispatch.
5. Commit and stop. Do not merge, rebase onto other branches, push, or dispatch other agents.

## 12. Definition of Done (project level)

All six mandatory scenarios automated and passing; 500-call load script with real numbers in the README; `check-invariants` returns zero violations; dashboard shows the mandatory metrics live; README with run instructions and `.env.example`; implemented vs proposed clearly separated; AI usage documented; Reto 1 document and the one-page 30% answer complete.
