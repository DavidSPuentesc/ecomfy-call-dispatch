Status: VERIFIED

(`scripts/verify.sh` passed with "No solution yet (before WP0). Nothing to verify." WP8 is docs only, so it has nothing to build or test.)

## What I did
- Re-checked every fact and price in `docs/reto1/00-esqueleto.md` against its source on 29-nov-2026.
- Wrote `docs/reto1/02-documento.md`. It follows the skeleton's sections 1-12 and adds a traceability table, a control matrix, an alternatives table with viability and complexity, an architecture sketch, a provider and cost table, a compliance table, a metrics table (definition, formula, data source), a phased plan, data requests to Ecomfy, a one-page final answer (section 12) and a "Fuentes" list. Each major section has a "Qué preguntaría un evaluador" box for rehearsal. Remove these boxes before delivery.
- Added a corrections note to `00-esqueleto.md`. Added a pointer in `01-pregunta-final.md` to section 12.

## Corrections found
- FCC "revoke all": the FCC voted a revised rule in September 2026. It was published in the Federal Register on 26-oct-2026 and took effect on 25-nov-2026. The skeleton said it was adopted on 9-sep. The exact vote date is not confirmed: one search summary said 30-sep, as order FCC 26-67, but no primary source confirmed it. I wrote "septiembre de 2026".
- First Orion: overage is tiered from $0.060 down to $0.035, not a flat $0.06. The $1,200/mo plan is annual and includes 20,000 calls.
- Telnyx Branded Calling: the pricing table says $0.075/call, but the same page has a cost example at $0.02/call. Flagged "a validar".
- Hiya: the plan tiers are listed. The setup fee and overage rate are not published.
- bytebacklaw.com returned 403. I replaced it with Orrick (Texas SB 140) and the Florida statute.
- Now verified, but only through search results or secondary sources (law firm notes, Cornell LII): the federal 8 a.m.-9 p.m. window (47 CFR 64.1200(c)(1)), the Reassigned Numbers Database, A2P 10DLC, and *McLaughlin v. McKesson* (20-jun-2025). I did not read the current eCFR text.
- Still "a validar": Florida calling hours and daily attempt limits, the deadline to honor a revocation, DNC exemption scope, reassigned.us fees, 10DLC fees, Twilio Voice Integrity price, and First Orion's 1,000-call price, which conflicts on its own page.

## Files touched
- `docs/reto1/02-documento.md` (new)
- `docs/reto1/00-esqueleto.md`, `docs/reto1/01-pregunta-final.md` (short notes)
- `docs/reports/WP8-report.md`

## How to run
Nothing to run. Read `docs/reto1/02-documento.md`.

## Checks not run
- I could not read the FCC PDF DA-26-12A1 directly (no PDF tool). Its content is taken from the Burr & Forman summary.
- I did not count the final answer's length with a tool. My estimate is about 480 words, so it should fit one page. Check it after export to PDF.

## Assumptions
- S1-S4 in section 1 of the document: web-form leads with consent, independent agents with their own numbers and dialers, call events obtainable from agents, contact = human conversation.

## Known limits
- The exact text of the brief's 8 Reto 1 questions is not in the repo. `docs/00-brief.md` only summarizes it. I reconstructed the questions from the skeleton, and the traceability table says so.
- This is not legal advice. The compliance section asks for review by a TCPA lawyer.

## Requests
1. Paste the literal text of the 8 Reto 1 questions and the 10 deliverable items from the original brief PDF into `docs/00-brief.md` (orchestrator-owned). Then the traceability table in `02-documento.md` can be checked word for word. The document's structure does not depend on this. Only the wording of the "Pregunta del enunciado" column might change.

## AI usage notes
- Claude (this worker) did the research through web-fetch and web search and wrote the whole document.
- The research found and fixed these errors in the skeleton (written earlier by the AI council): the FCC adoption date, First Orion's overage and annual plan, and the bytebacklaw source, which no longer loads.
- One search summary gave Florida rules "from memory". I did not use them, and they stay "a validar".
- No numbers were invented. The only worked numbers are a labeled hypothetical cost example and the 20 % -> 26 % baseline illustration.
