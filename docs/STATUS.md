# STATUS (owned by the orchestrator)

Updated after every integration. One line per package.

| WP | Status | Branch | Last commit | Blockers |
|---|---|---|---|---|
| Gate 0 Codex smoke | smoke passed but **real worktrees fail** (sandbox cannot write bin/obj or .git/worktrees/*/index.lock with parallel runs) -> Codex packages now go to Claude workers; was **passed** 2026-11-29 (codex-cli 0.166.0, Windows 11) | - | - | needs `-s workspace-write --add-dir <repo .git>` and stdin closed; `--full-auto` no longer exists |
| WP0 Foundation | **done** 2026-11-29, tag `contracts-v1` | main | 810032d | none |
| WP1 Domain | **integrated** (codex code, orchestrator verified+committed; approved by claude reviewer) | wp/1-domain | - | none |
| WP2 Persistence | **integrated** (orchestrator; concurrency audit fixed: sweep FOR NO KEY UPDATE) | wp/2-persistence | merged | none |
| WP3 Application | **integrated** (codex + claude fix round, approved r2) | wp/3-application | merged | none |
| WP4 API | **integrated** 2026-11-30 (claude, approved r2; combined suite 114/114) | wp/4-api | merged | none |
| WP5 Simulator | **integrated** (codex + claude fix round, approved r2) | wp/5-simulator | merged | load numbers: run in WP9 |
| WP6 Dashboard | **integrated** 2026-11-30 (claude, approved r2) | wp/6-web | merged | note: stale snapshot can briefly show agent AVAILABLE |
| WP7 Scenarios | **integrated** 2026-11-30 (claude; approved by code-reviewer + concurrency-auditor); follow-ups in main: t6 claim.committed written, timestamp-order invariant dropped (false positives), BUSY/PENDING invariants added, R2 documented; suite 126/126 | wp/7-scenarios | merged | optional: accept counts as heartbeat (owner) |
| WP8 Reto 1 | **integrated** (approved); literal questions added, P7 product section 6.3 added by orchestrator | wp/8-reto1 | merged | owner to review 6.3; sections 10 and 12 consistency |
| WP9 Docs | **integrated** 2026-11-30 (claude; fact-checked; orchestrator fixed: p99 cause marked as hypothesis, API port 5000 everywhere) | wp/9-docs | merged | owner: clean-machine run of README section 3 |
| WP10 Hardening | **integrated** 2026-11-30 (126/126, race 3/3, mutation demo rehearsed, scans clean) | wp/10-hardening | merged | owner: /defense, final tag. Done 2026-11-30: dashboard live check (owner), clean clone from GitHub builds + 134/134 tests + web build |

Post-hardening (2026-11-30): late offers (freed agents join calls still ringing, migration 002), dashboard test controls (reset, simultaneous test, hang-up tests), EN/ES UI; Reto 1 rehearsal boxes moved out of the repo.

## Definition of Done checklist (AGENTS.md section 12)

- [x] Six mandatory scenarios automated and green
- [x] 500-call load numbers (3 runs, hardware noted) in README
- [x] `check-invariants` zero violations
- [x] Dashboard shows mandatory metrics live (owner checked 2026-11-30)
- [x] README, `.env.example`, implemented vs proposed table
- [x] AI usage documented
- [x] Reto 1 document and one-page final answer
- [ ] Defense rehearsed
