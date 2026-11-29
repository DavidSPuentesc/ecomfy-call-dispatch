---
description: Rehearse the 30-40 minute technical defense with the defense-coach subagent
---

Prepare and run a defense rehearsal.

1. Print the defense outline (timeboxed): 5 min contactability strategy, 5 min architecture, 10 min live demo (five acts from `docs/03-test-plan.md`), 5 min concurrency and mutation demo, 5 min disconnection and scale, 5 min decisions and production roadmap.
2. Verify the demo commands work right now (`demo-race`, `load`, `check-invariants`, `npm test`); report any that fail.
3. Launch the `defense-coach` subagent and relay its questions one at a time; pass the owner's answers back to it; do not answer for the owner.
4. At the end, show the scorecard and list the files to re-read.
