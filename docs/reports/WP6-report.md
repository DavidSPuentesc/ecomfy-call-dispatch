Status: VERIFIED

Fix round (review `WP6-review-claude.md` on 3403d97): the blocker and both notes are fixed, see "Fix round" below.

`scripts/verify.sh` (no flags) passed in this worktree: .NET build 0 warnings/0 errors, `dotnet test` found no tests yet in the three test projects (WP1–WP3 not merged), web build OK. Gaps listed under "Checks not run".

## What I did

- `/` dashboard: 7 mandatory indicators + 9 extra (p50/p95/p99, offers per call, lost claims, abandonment rate, no-agent, stale agents, tx retries). Each tile has a one-line "why this matters" shown as visible text and as a `title` tooltip. There is a calls table (all columns from the package) and an agents table (status, campaigns, products, calls received = `offersReceived`, accepted, a per-row ⚠ stale flag, a link to the panel). Live updates come from `/api/stream/dashboard`.
- `/agent/:id` agent panel: AVAILABLE/BUSY/OFFLINE buttons, offers with a countdown from `ringExpiresAt`, Accept/Reject, and the 409/503 code mapped to a message (`ALREADY_TAKEN` → "Already taken…"). Heartbeat every 5 s, `ack` on `offer.created`, a Complete button for the current call. Every SSE (re)open refetches `/api/agents/{id}/snapshot`.
- Dev controls on the dashboard: "+ Agent", "Incoming call" and "Race demo". The race demo creates 3 fresh agents on a product unique to the run, sends one `call.incoming` and fires 3 `accept`s with `Promise.all`. It then prints one line per agent (200 or the 409 code) and the winner count. A count other than 1 is flagged as an invariant break.
- `?mock=1`: an in-browser fake of the REST + SSE contract (`web/mock/mockBackend.ts`) with seeded generated traffic, so the UI can be shown without the backend.
- Tests: `npm --prefix web test` runs 14 tests with `node:test` (formatting, countdown, stale flag, dashboard/agent reducers, stale-offer filter, conflict messages, mock ring-all / one winner / duplicate / timeout / no-agent). All 14 pass.

## Files touched (all under `web/`)

`package.json` (adds the `test` script only, no dependencies), `tsconfig.app.json` (excludes `*.test.ts` from the app type check), `vite.config.ts` (`/api` dev proxy), `index.html` (title), `README.md`, `src/{App.tsx,App.css,index.css,types.ts,logic.ts,logic.test.ts,api.ts,Dashboard.tsx,DevControls.tsx,AgentPanel.tsx}`, `mock/{mockBackend.ts,mockBackend.test.ts}`.

## How to run

```
npm --prefix web run dev                      # http://localhost:5173/?mock=1 without backend
API_URL=http://localhost:5295 npm --prefix web run dev   # against the real API (default target)
npm --prefix web test
npm --prefix web run build
```

## Checks not run

- **Screenshots**: blocked by the sandbox. I can't reach a browser outside the worktree (`ls` on the Chrome path was denied), so there are none. The orchestrator should run `npm --prefix web run dev`, open `/?mock=1` and `/agent/AGT-001?mock=1`, and capture both.
- **Against the real API**: WP4 isn't merged yet, so this is untested. The SSE event names and payloads are coded straight from `docs/02-contracts.md` and `Results.cs`.
- No `dotnet test` coverage came from this package. The test projects had no tests at `dbda0ba`.

## Fix round

- **Blocker (stale offers).** `AgentState` now has `closed: string[]` (the last 200 call ids). `applyAgentEvent` records the `callId` of every event that ends an offer: `call.assigned`, `call.taken`, `offer.cancelled`, `offer.expired` and the terminal `call.*` events. `snapshot.pendingOffers` and `offer.created` are filtered against that list. A snapshot fetched before `call.taken` that arrives after it, or a late `offer.created`, can no longer show a finished call as ringing. New test: `agent: a closed call never comes back from a stale snapshot or a late offer.created`. It failed before the fix and passes after it.
- **Mock out of the prod bundle.** `api.ts` loads `mock/mockBackend.ts` with dynamic `import()`. The build now emits it as its own chunk (`mockBackend-*.js`, 8 kB), loaded only with `?mock=1`. In mock mode `subscribe` attaches the listener before calling `onOpen`, so no event is lost between the snapshot and the subscription.
- **Template assets.** Deleted `web/src/assets/{hero.png,react.svg,vite.svg}`. Nothing referenced them.
- Checks: `bash scripts/verify.sh` → `verify OK`; `npm --prefix web test` → 14/14; `npm --prefix web run lint` → clean.
- Not fixed (out of the review's scope): a stale snapshot still overwrites `agent` (status/currentCallId). The next snapshot or `agent`-related event corrects it.

## Assumptions

- The dashboard `snapshot` SSE payload is `{ metrics, calls, agents }`. The contract only says "métricas + llamadas recientes + agentes", and no C# type defines it. The UI also refetches the three REST endpoints on every (re)connect, so a different shape only loses the SSE copy.
- The agent `snapshot` is `AgentSnapshotDto` = `{ agent, pendingOffers }` (from `Results.cs`).
- SSE events carry ids, not timings, so after any `call.*` event the dashboard refetches `/api/calls?limit=100`, `/api/agents` and `/api/metrics/snapshot`, debounced to at most once every 2 s. That keeps `assignmentMs`, `ringMs` and the counters accurate without computing them on the client.
- New agents start `OFFLINE`, so dev controls `PATCH` them to `AVAILABLE`. `POST /api/campaigns` for an existing campaign may fail, and that is ignored.
- On `call.completed` for its own call, the panel sets the agent to `AVAILABLE`. On `call.failed` it sets `OFFLINE`. Both then get corrected by the snapshot.

## Known limits

- The countdown uses the browser clock and is display-only. Accept is not disabled at 0 s, because the server decides expiry (`CALL_EXPIRED`).
- The per-row stale flag uses `lastSeenAt` from the last refetch against a hardcoded 15 s TTL (the `Dispatch:HeartbeatTtlSeconds` default). The authoritative count is `staleAgents` from metrics.
- Mock mode: each tab has its own simulated world. The dashboard and agent tabs don't share state, so open `/agent/AGT-001?mock=1` to see offers (bots AGT-002..004 answer most calls). The mock proves nothing about concurrency, since JS is single-threaded.
- The calls table keeps the latest 100 and doesn't paginate.

## Requests

1. **Vitest vs. no new dependencies.** WP6-web.md asks for Vitest tests, but the dispatch prompt forbids new npm dependencies and Vitest isn't installed. I used Node's built-in `node:test` with `--experimental-strip-types` (Node 22.17), which needs no dependency. If Vitest is wanted, approve the dependency and I'll port the tests (same assertions).
2. **`scripts/verify.sh`**: please add `npm --prefix web test --silent` next to the web build. Right now verify doesn't run the web tests.
3. **API port conflict.** `launchSettings.json` uses `http://localhost:5295`, while WP5-simulator.md uses `--base-url http://localhost:5000`. The web proxy defaults to 5295, overridable with `API_URL`. Please pick one in the docs.
4. **Contract gap.** Please freeze the dashboard `snapshot` SSE shape (I assume `{ metrics, calls, agents }`) in `docs/02-contracts.md` and tell WP4.
5. **CORS.** No change is needed if the UI is served by the Vite dev server (same-origin proxy). Serving `web/dist` from another origin would need CORS in WP4.

## AI usage notes

All code in this package was generated by Claude (Opus 5.5) as the WP6 worker. Corrections made during the session:
- A type error in the `call.assigned` reducer (optional chaining did not narrow `s.agent`), found by `tsc` and fixed.
- The test files were initially included in the app `tsc` build (no `@types/node` types for `node:test`), so they are now excluded from `tsconfig.app.json`.
- An oxlint `set-state-in-effect` warning: the notice now lives in the reducer instead of being copied by an effect.
- The countdown originally disabled Accept at 0 s. I removed that because browser clock skew could block a valid accept.
- Fix round: Claude generated the stale-offer filter and the dynamic mock import. The failing test was written first and confirmed red.
The owner should review the race-demo flow in `DevControls.tsx` and the reconnect logic in `api.ts#subscribe` before the defense.
