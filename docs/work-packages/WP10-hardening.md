# WP10 — Hardening and defense rehearsal

Owner: orchestrator. Branch `wp/10-hardening`. Cross-cutting; runs only after all other packages are integrated.

## Scope
- Full verification on `main`: build with warnings as errors, whole test suite, race test repeated 3 times, `check-invariants` after a 500-call load.
- Security and secrets scan (no keys, `.env.example` only), dependency review, remove dead code and TODOs.
- Review pass by the other model on the claim path (`AcceptOffer`) and the sweeper.
- Defense rehearsal (`/defense`): the 30-40 minute outline, the five-act demo, the mutation demo, the questions an evaluator would ask and answers.
- Prepare the delivery: clean history check (small commits, readable messages), final tag, zip or repository link.

## Acceptance
All items in `AGENTS.md` section 12 checked off in `docs/STATUS.md`.
