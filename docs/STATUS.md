# STATUS (owned by the orchestrator)

Updated after every integration. One line per package.

| WP | Status | Branch | Last commit | Blockers |
|---|---|---|---|---|
| Gate 0 Codex smoke | **passed** 2026-11-29 (codex-cli 0.166.0, Windows 11) | - | - | needs `-s workspace-write --add-dir <repo .git>` and stdin closed; `--full-auto` no longer exists |
| WP0 Foundation | **done** 2026-11-29, tag `contracts-v1` | main | 810032d | none |
| WP1 Domain | running (codex, wave 1a) | wp/1-domain | - | none |
| WP2 Persistence | in progress (orchestrator) | wp/2-persistence | - | none |
| WP3 Application | running (codex, wave 1a) | wp/3-application | - | none |
| WP4 API | queued (wave 1b) | wp/4-api | - | none |
| WP5 Simulator | running (codex, wave 1a) | wp/5-simulator | - | none |
| WP6 Dashboard | queued (wave 1b) | wp/6-web | - | none |
| WP7 Scenarios | pending | wp/7-scenarios | - | WP1-WP4 |
| WP8 Reto 1 | worker finished (claude), awaiting `/review WP8` | wp/8-reto1 | d7f979d | request: literal text of the 8 Reto 1 questions for `docs/00-brief.md` |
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
