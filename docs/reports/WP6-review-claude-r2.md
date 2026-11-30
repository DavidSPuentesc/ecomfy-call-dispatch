Reviewed commit: e4016a8
Verdict: APPROVED

Re-review of 3403d97..e4016a8. `npm --prefix web run build` OK, `npm --prefix web test` 14/14 pass. Ownership clean: only `web/**` plus `docs/reports/WP6-*`.

## Previous findings
- Blocker (stale snapshot / late offer.created re-adding a finished call): resolved. web/src/logic.ts:83-88 records callId in `closed` for every event that ends an offer (call.taken/assigned/cancelled/expired/completed/failed, terminal statuses); :96 and :98 filter snapshot `pendingOffers` and `offer.created` against it. `next === s` does not skip the close when the offer was not yet in state, because those branches always return a new object. Test web/src/logic.test.ts:88-97 covers call.taken -> stale snapshot -> late offer.created, and checks that an unrelated call still gets in.
- Mock in the prod bundle: resolved. web/src/api.ts:8-17 uses dynamic `import()`; the build emits a separate `mockBackend-*.js` chunk that loads only with `?mock=1`. The mock `subscribe` unsubscribes correctly if it is torn down before the import resolves (api.ts:60-68).
- Unused template assets: removed. Nothing still references them.

## Checked again
- Uniqueness is decided by the server only. Accept/reject show the server's 200/409/503 and then refetch the snapshot (AgentPanel.tsx:46-53).
- Every SSE (re)open triggers a snapshot resync (AgentPanel.tsx:28-31).
- The mandatory metrics are unchanged since the last review.

## Non-blocking
- web/src/logic.ts:96: a stale snapshot still replaces `agent` wholesale. If `call.assigned` lands before an older snapshot response, the panel briefly shows AVAILABLE with no Complete button until the next snapshot. The server state is unaffected. Optional fix: keep `s.agent` when `s.agent.currentCallId` is set and is not in `closed`.
- docs/reports/WP6-report.md:5 says `dotnet test` "found no tests yet (WP1-WP3 not merged)". That is outdated now that WP1-WP3 are on main. The orchestrator's integrate run will cover it.

## Evaluator question
"Your agent screen fetches a snapshot asynchronously while events keep arriving. How do you stop a call that was already taken from ringing again?"
Answer: the reducer keeps a bounded list of call ids that have closed for this agent. Snapshots and late `offer.created` events are filtered against it, so a stale view can never bring an offer back. Even if one did, accepting it would hit the database transaction and return 409. The UI is a view and never the arbiter.
