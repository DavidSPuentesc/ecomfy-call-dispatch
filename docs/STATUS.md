# STATUS (owned by the orchestrator)

Updated after every integration. One line per package.

| WP | Status | Branch | Last commit | Blockers |
|---|---|---|---|---|
| Gate 0 Codex smoke | smoke passed but **real worktrees fail** (sandbox cannot write bin/obj or .git/worktrees/*/index.lock with parallel runs) -> Codex packages now go to Claude workers; was **passed** 2026-11-29 (codex-cli 0.166.0, Windows 11) | - | - | needs `-s workspace-write --add-dir <repo .git>` and stdin closed; `--full-auto` no longer exists |
| WP0 Foundation | **done** 2026-11-29, tag `contracts-v1` | main | 810032d | none |
| WP1 Domain | **integrated** (codex code, orchestrator verified+committed; approved by claude reviewer) | wp/1-domain | - | none |
| WP2 Persistence | **integrated** (orchestrator; concurrency audit fixed: sweep FOR NO KEY UPDATE) | wp/2-persistence | merged | none |
| WP3 Application | **integrated** (codex + claude fix round, approved r2) | wp/3-application | merged | none |
| WP4 API | fix + wiring round running (claude) | wp/4-api | 5c494d2 | review blocker: sweeper cancellation filter |
| WP5 Simulator | **integrated** (codex + claude fix round, approved r2) | wp/5-simulator | merged | load numbers need WP4 |
| WP6 Dashboard | fix round running (claude) | wp/6-web | - | review blocker: stale snapshot reopens offers |
| WP7 Scenarios | ready after WP4 | wp/7-scenarios | - | WP4; add complete_races_reaper and offline_sweep_races_accept (from WP2 audit) |
| WP8 Reto 1 | **integrated** (approved) | wp/8-reto1 | merged | before delivery: paste literal Reto 1 questions into docs/00-brief.md |
| WP9 Docs | pending | wp/9-docs | - | WP1-WP7 |
| WP10 Hardening | pending | wp/10-hardening | - | all |

## Definition of Done checklist (AGENTS.md section 12)

- [ ] Six mandatory scenarios automated and green
- [ ] 500-call load numbers (3 runs, hardware noted) in README
- [ ] `check-invariants` zero violations
- [ ] Dashboard shows mandatory metrics live
- [ ] README, `.env.example`, implemented vs proposed table
- [ ] AI usage documented
- [ ] Reto 1 document and one-page final answer
- [ ] Defense rehearsed
