# WP6 — Dashboard and agent panel

Owner: Codex. Branch `wp/6-web`. Owns: `web/**`.

## Goal
Real-time monitoring UI (mandatory metrics) and a manual agent panel to accept or reject calls from a browser tab.

## Stack
Vite + React + TypeScript, no UI framework required (plain CSS or a small dependency approved via request). One `EventSource` per stream with automatic reconnect and a snapshot refetch.

## Scope
- `/` Dashboard: general indicators (incoming, in distribution, assigned, unanswered, agents available, agents busy, average assignment time) plus the extra metrics (p50/p95/p99, offers per call, lost claims, abandonment rate, no-agent calls, stale agents) each with a short "why this matters" tooltip. Calls table (call id, campaign, product, time, status, winner, time to assignment, ring time, simulated provider connect time). Agents table (id/name, status, campaigns, calls received, accepted). Live updates via `/api/stream/dashboard`.
- `/agent/:id` Agent panel: set status, shows incoming offers with a countdown from `ringExpiresAt`, **Accept** and **Reject** buttons, shows "already taken" feedback on 409, reconnect handling using `/api/agents/{id}/snapshot`.
- Dev controls: buttons to create agents and to simulate an incoming call and the **Race demo** (calls the API endpoints used by `demo-race`).
- Work against a tiny mock server (`web/mock/`) that replays the contract so the UI can be built before the backend exists.
- Status colors must not rely on color alone (text/icon too). Accessible labels on buttons.

## Acceptance
- `npm --prefix web run build` passes with no TypeScript errors; a few component tests (Vitest) for formatting and the offer countdown; screenshots in the report.
- Works with the mock server and, once integrated, with the real API.

## Out of scope
Backend changes; authentication.
