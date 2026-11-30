# STATUS (owned by the orchestrator)

Updated after every integration. One line per package.

| WP | Status | Branch | Last commit | Blockers |
|---|---|---|---|---|
| Gate 0 Codex smoke | **passed** 2026-11-29 (codex-cli 0.166.0, Windows 11) | - | - | needs `-s workspace-write --add-dir <repo .git>` and stdin closed; `--full-auto` no longer exists |
| WP0 Foundation | pending | main | - | none (dotnet 10.0.404 present) |
| WP1 Domain | pending | wp/1-domain | - | WP0 |
| WP2 Persistence | pending | wp/2-persistence | - | WP0 |
| WP3 Application | pending | wp/3-application | - | WP0 |
| WP4 API | pending | wp/4-api | - | WP0 |
| WP5 Simulator | pending | wp/5-simulator | - | WP0 |
| WP6 Dashboard | pending | wp/6-web | - | WP0 |
| WP7 Scenarios | pending | wp/7-scenarios | - | WP1-WP4 |
| WP8 Reto 1 | pending | wp/8-reto1 | - | none (can start now) |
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
