# Work packages and waves

Each package = one worktree + one branch + a closed set of owned paths (AGENTS.md section 7). Parallel work is safe because no two active packages own the same file, and shared files are frozen by WP0.

## Dependency graph and waves

```
Gate 0   scripts/doctor.sh --codex-smoke   (Codex can read, write, run dotnet and commit in its sandbox?)
         FAIL => every "Codex" package below goes to a Claude worker; cross-review = code-reviewer + concurrency-auditor
Wave 0   WP0 Foundation (orchestrator, sequential) ──► tag contracts-v1
         WP8 Reto 1 document (Claude worker) ──────────────────────────────► runs in parallel, independent of code
Wave 1a  (after contracts-v1; max 3 workers at once, so reviews keep up)
         WP1 Domain state machine          Codex
         WP3 Application use cases         Codex
         WP5 Simulator + load runner       Codex
         WP2 Persistence + atomic claim    Orchestrator (critical path, written by hand with review)
Wave 1b  (as soon as one 1a slot frees up)
         WP4 API + realtime + adapter      Codex   (against fakes until WP2/WP3 are integrated)
         WP6 Dashboard (web/)              Codex
Wave 2   (after WP1-WP4 are integrated)
         WP7 Scenarios + concurrency tests Claude worker (reviewed by Codex)
Wave 3   WP9 Final docs + real load numbers (Claude worker), WP10 Hardening + defense rehearsal (orchestrator)
```

Cross-review rule: Codex-written packages are reviewed by Claude (`code-reviewer`), Claude-written packages by Codex (`scripts/run-agent.sh codex WP<n> --review`, see `.claude/commands/review.md`). A review names the commit it reviewed; a branch that moves afterwards is reviewed again.

## Packages

| WP | Name | Default owner | Depends on | Branch |
|---|---|---|---|---|
| WP0 | Foundation, contracts, schema | Orchestrator | none | `main` |
| WP1 | Domain state machine | Codex | WP0 | `wp/1-domain` |
| WP2 | Persistence and atomic claim | Orchestrator | WP0 | `wp/2-persistence` |
| WP3 | Application use cases | Codex | WP0 | `wp/3-application` |
| WP4 | API, SSE, telephony adapter | Codex | WP0 (fakes), WP2/WP3 to wire | `wp/4-api` |
| WP5 | Simulator and load runner | Codex | WP0 contracts | `wp/5-simulator` |
| WP6 | Dashboard and agent panel | Codex | WP0 contracts | `wp/6-web` |
| WP7 | Scenario and concurrency tests | Claude worker | WP1-WP4 | `wp/7-scenarios` |
| WP8 | Reto 1 strategy document | Claude worker | none | `wp/8-reto1` |
| WP9 | Final docs and numbers | Claude worker | WP1-WP7 | `wp/9-docs` |
| WP10 | Hardening and defense rehearsal | Orchestrator | all | `wp/10-hardening` |

## Time budget (target 8 h of owner time, matching the brief's 7-9 h; agents run in the background)

Gate 0 15 min · WP0 45 min · Wave 1 reviews 90 min · WP2 90 min · integration 45 min · WP7 60 min · numbers + docs 60 min · Reto 1 review 60 min · defense rehearsal 45 min.

**Cut order if time is short** (first to go first):
1. Dashboard polish (keep the mandatory indicators, call table and agent table, live).
2. Load ramp beyond 500 calls (`--ramp`); keep the two mandatory 500-call variants with 3 runs each.
3. Artificial delay toggle and SSE end-to-end test; the race is already proven at the DB and HTTP level.
4. Delivery ack (t4, `POST /calls/{id}/ack`); document it as future work.
5. Reaper for a lost agent after accept: keep the explanation, the stale flag and the SQL in `docs/01`; implement only if time remains (the brief asks to *explain* that case, not to implement it).
6. Extra metrics beyond p50/p95/p99, offers per call and lost claims.

**Never cut** (what the evaluator checks): single assignment proven by repeatable tests with one command, the six mandatory scenarios, real 500-call numbers, `check-invariants`, README that runs without help plus `.env.example`, architecture diagram, implemented vs. proposed, AI usage, Reto 1 with all 8 questions and the one-page 30% answer with its baseline.
