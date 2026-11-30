Status: VERIFIED

`bash scripts/verify.sh` (full, Docker) on this branch: build OK, Domain 16, Application 18, Simulator 12, Integration 80 = 126/126 passed, `verify OK`. The web build step was skipped because `web/node_modules` does not exist in this worktree. WP9 changes only Markdown, so this verifies that nothing else was touched; it does not check the docs themselves.

## What I did

- `README.md` (Spanish): replaced the kit README. It covers the stack and why, prerequisites, how to run each piece (db, API, dashboard, simulator, tests), the `.env.example` table, an embedded Mermaid diagram, the claim in four steps, the ADR table, the six scenarios with their test names, the load results, the t0-t7 latency table with where each mark is taken in code and how to optimize each segment, scale-out, telephony integration, known limits, the Implementado / Parcial / Propuesto table and the production roadmap.
- `docs/ai-usage.md`: tools and real roles. Covers the Gate 0 pass and the later Codex sandbox failure (exact errors taken from the WP1 report), the move to Claude workers with `code-reviewer` + `concurrency-auditor` as cross-review (declared as a loss of reviewer independence), and 11 concrete things the reviews and tests caught, each with its report or commit. Also what was not delegated and what was written by hand. On that last point the reports record no hand-written code, and the doc says so.
- `docs/decisions/`: new ADR-005 (`FOR NO KEY UPDATE`, with the F1 test evidence) and ADR-006 (R2, presence cutoff before the lock). ADR-001 got an implementation note (pool 100, `max_connections=150`, claim p99 spread). ADR-002 got the result (no distribution interface was added; 50 offers per call). ADR-003 got an explicit "why SSE and not WebSockets" section, plus the 256-message drop policy and the missing outbox.
- `docs/diagrams/arquitectura.md`: a component diagram and a sequence diagram of three simultaneous accepts (Mermaid).

## Files touched

`README.md`, `docs/ai-usage.md`, `docs/decisions/ADR-001-postgres-sin-redis.md`, `ADR-002-ring-all-unico.md`, `ADR-003-dotnet-sse.md`, `ADR-005-for-no-key-update.md` (new), `ADR-006-corte-de-presencia-antes-del-lock.md` (new), `docs/diagrams/arquitectura.md` (new), `docs/reports/WP9-report.md`.

## How to check it

Read `README.md` sections 3 and 8, and compare section 8 with `docs/load/2026-11-30/README.md` and the three `saturation-*.json` files.

## Checks not run

- **I did not follow the README's run instructions end to end** (`docker compose`, `dotnet run --no-launch-profile`, dashboard against port 5000, `demo-race`, `check-invariants`). The commands are built from the code: Kestrel's default port is 5000 with no launch profile, `launchSettings.json` uses 5295, the Vite proxy defaults to 5295 and is overridable with `API_URL`, the simulator defaults to `--base-url http://localhost:5000`, and `check-invariants` needs `ConnectionStrings__Postgres`. Someone should still do a clean-machine run before delivery (WP9 acceptance: "a teammate can run everything from the README").
- I did not render the Mermaid diagrams. They use plain `flowchart`/`sequenceDiagram` syntax but have not been seen on GitHub.
- `npm --prefix web test` was not run here (no `node_modules`). The README's count of 14 comes from the WP6 report.

## Assumptions

- Load numbers come only from `docs/load/2026-11-30/` (orchestrator instruction). The package file says "backed by a run output stored in `docs/reports/`". The JSON is in `docs/load/`, and the README cites it there.
- Without a launch profile the environment is `Production`. From reading `Program.cs`, the only thing that depends on it is the demo-delay guard, so the README says nothing else changes.
- The README says `dotnet run` does not read `.env`. `appsettings.json` has the same defaults as `.env.example`, so a local run needs no configuration.

## Known limits

- The latency "how to optimize" items and the scale-out section are proposals. They are labeled as such and none of them was measured.
- The base variant (500 calls / 500 agents) and the ramp were not run. The README marks the load row as **Parcial** and says so in section 8.
- In run 2, 49 calls were assigned (451 `UNANSWERED`). The README reports that without a cause, since nobody investigated it.

## Requests

1. **launchSettings.json vs `.env.example` port (orchestrator, affects WP4/WP6).** I documented `--no-launch-profile` (port 5000) as the main path, with a note for 5295. A cleaner fix is to set the `http` profile's `applicationUrl` to `http://localhost:5000` and the Vite proxy default to 5000 as well. Then plain `dotnet run` and `npm run dev` would work with no flags. If you do that, simplify README section 3.2/3.3.
2. **Clean-machine run of README section 3** before delivery, ideally by the owner (see "Checks not run").
3. **Run 2 had 49 assignments.** Optional: check whether one bot lost its SSE stream at the wrong moment. It is not an invariant violation, but an evaluator may ask about it.
4. **`docs/03-test-plan.md` load variants.** The base 500/500 variant and the ramp are still pending. If they get run, put the JSON in `docs/load/` and I (or the orchestrator) will add a row.
5. **Package file wording.** `WP9-docs.md` says load output must be stored in `docs/reports/`, but it lives in `docs/load/`. Suggest updating the package file. This is not a conflict with the contracts.

## AI usage notes

- All of WP9 was generated by Claude (WP9 worker) from the reports, STATUS.md, the git log and reads of the code (`PgCallRepository`, `Program.cs`, `WebhookEndpoints`, `launchSettings.json`, `vite.config.ts`, simulator `Program.cs`).
- Corrected while writing: (1) my first ADR-003 text said "no offers were lost" during the SSE drops, which no run output backs up, so it now says "0 errors and 0 invariant violations". (2) I first explained run 2's 49 assignments as "one call not claimed in time", which was a guess; it now states the numbers and says the cause was not investigated. (3) The first ai-usage draft said the owner reviewed and approved each integration. No report records that, so it now lists only the owner decisions that are on record. (4) I checked the hangup-before-commit limit in `WebhookEndpoints` (an unknown call returns 202) before wording it.
- The owner should read ADR-005 and ADR-006 closely before the defense. They are the two decisions an evaluator is most likely to probe.
