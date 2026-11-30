Reviewed commit: 3fe9e6d

Verdict: APPROVE (code-reviewer subagent, round 2). verify.sh --unit: 18/18 Application tests green.

Both round-1 blockers fixed: SweeperService.TickAsync only runs expiry then the agent sweeps (the WP4 host owns the timer); ReceiveCall publishes offer.created before the post-commit read and passes ct (test offers_are_published_even_if_the_post_commit_read_fails). All four non-blocking notes handled. Ownership clean; payloads match the SSE table.

Non-blocking: if expiry throws, the reaper is skipped that tick; the WP4 hosted service must catch and keep ticking.

Evaluator question: "What happens to agents if the dashboard read fails after a call is received?" Answer: the call is committed RINGING and offer events were built from the command and commit result before that read, so every agent still rings; only the dashboard's call.created is lost and a refresh recovers it.
