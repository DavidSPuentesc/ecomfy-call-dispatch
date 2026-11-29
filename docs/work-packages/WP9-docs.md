# WP9 — Final documentation and real numbers

Owner: Claude worker. Branch `wp/9-docs`. Owns: `README.md`, `docs/ai-usage.md`, `docs/decisions/**`, `docs/diagrams/**`.

## Goal
The deliverable-quality README and technical documentation, with only real numbers.

## Scope
- `README.md` (Spanish): what it is, stack and justification, prerequisites, install and run (one-command paths), `.env.example` variables, architecture diagram (Mermaid in `docs/diagrams/` and embedded), key decisions (links to ADRs), the six scenarios and how each is tested, load results (script command and the numbers from 3 real runs with hardware), known limitations, production roadmap, and a table **Implementado / Parcial / Propuesto**.
- `docs/ai-usage.md` (Spanish): tools used (Claude Code as orchestrator, Codex as implementer), for what, what was corrected or rejected (concrete examples taken from `docs/reports/`), what was written by hand.
- Update ADRs if decisions changed during implementation.
- Latency section: the t0-t7 table with where each timestamp is taken and how to optimize.
- Scale-out section: what changes with several instances (SSE bus via `LISTEN/NOTIFY` or Redis pub/sub, connection pool sizing, sweeper safety).
- Telephony integration section from `docs/01-architecture.md` section 8.

## Acceptance
- A teammate with .NET, Docker and Node can run everything from the README with no other help.
- No number in the README that is not backed by a run output stored in `docs/reports/` (paste the JSON from the simulator).

## Out of scope
Changing code. Doc bugs found in code behavior go to `## Requests`.
