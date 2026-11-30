Reviewed commit: 3403d97

Verdict: CHANGES REQUIRED (code-reviewer subagent). Build and 13/13 web tests green; ownership clean; contracts and mandatory metrics match.

Blocker: web/src/logic.ts:231-233 re-adds offers from `offer.created` and `snapshot` without checks. The async loadSnapshot() in AgentPanel.tsx:21-30 can land after call.taken/call.unanswered and show a finished call as ringing again; a late offer.created does the same. Fix: add `closed: string[]` to AgentState, push callId on call.assigned, call.taken, offer.cancelled, offer.expired and terminal events, filter offer.created and snapshot pendingOffers against it; add a test: call.taken then a stale snapshot containing that offer.

Non-blocking: api.ts:2 imports the mock statically (use dynamic import() so it stays out of the prod bundle); remove unused template assets in web/src/assets/.

Evaluator question: "What if two agents click Accept at the same moment?" Answer: both POSTs reach the server; the DB transaction lets exactly one win, the loser gets ALREADY_TAKEN; the UI only shows the result.
