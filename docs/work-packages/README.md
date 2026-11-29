# Work packages and waves

Each package = one worktree + one branch + a closed set of owned paths (AGENTS.md section 7). Parallel work is safe because no two active packages own the same file, and shared files are frozen by WP0.

## Dependency graph and waves

```
Wave 0   WP0 Foundation (orchestrator, sequential) ──► tag contracts-v1
         WP8 Reto 1 document (Claude worker) ──────────────────────────────► runs in parallel, independent of code
Wave 1   (after contracts-v1; max 4 workers at once)
         WP1 Domain state machine          Codex
         WP3 Application use cases         Codex
         WP5 Simulator + load runner       Codex
         WP6 Dashboard (web/)              Codex
         WP2 Persistence + atomic claim    Orchestrator (critical path, written by hand with review)
         WP4 API + realtime + adapter      Codex   (start when WP1/WP3 public surface is stable, or against fakes)
Wave 2   (after WP1-WP4 are integrated)
         WP7 Scenarios + concurrency tests Claude worker (reviewed by Codex)
Wave 3   WP9 Final docs + real load numbers (Claude worker), WP10 Hardening + defense rehearsal (orchestrator)
```

Cross-review rule: Codex-written packages are reviewed by Claude (`code-reviewer`), Claude-written packages by Codex (`scripts/run-agent.sh codex REVIEW-WP<n>` style prompt, see `.claude/commands/review.md`).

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

## Time budget (target 8 h of owner time; agents run in the background)

WP0 45 min · Wave 1 reviews 90 min · WP2 90 min · integration 45 min · WP7 60 min · numbers + docs 75 min · Reto 1 review 60 min · defense rehearsal 45 min. Cut order if time is short: dashboard polish, extra simulator profiles, extra metrics. Never cut: race tests, scenarios, Reto 1, README.
