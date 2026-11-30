# WP8 — Reto 1 strategy document

Owner: Claude worker (needs web research). Branch `wp/8-reto1`. Owns: `docs/reto1/**`. Can start immediately, independent of code.

## Goal
The full Reto 1 deliverable in Spanish, following `docs/reto1/00-esqueleto.md`, plus the one-page final answer in `docs/reto1/01-pregunta-final.md` merged at the end of the main document.

## Scope
- Re-verify every fact and price listed in the skeleton against the cited sources (today's date matters); fix or flag what changed. Mark anything unverified as "a validar".
- Write `docs/reto1/02-documento.md` (single document, sections 1-12). Include: layered diagnosis, prioritized hypotheses, control matrix, alternatives with viability/complexity, proposed solution with components, provider table with cost ranges and sources, compliance section, metrics table (definition, formula, data source), phased plan, data requests to Ecomfy, assumptions.
- Final answer (max one page): baseline definition (relative vs. percentage points stated), what to build first, pilot design with control group, metrics and guardrails, what is not promised, decision criterion.
- Be concise and technical; no marketing tone; no invented numbers; label hypothetical examples as such; do not recommend number rotation.

## Acceptance
- A traceability table at the top maps each of the brief's 8 questions and each of its 10 deliverable items (diagnosis, hypotheses, alternatives, solution, architecture, providers, cost, viability/complexity, metrics with formula and data source, implementation plan) to the section that answers it. Nothing in the brief is left unmapped.
- The control matrix separates what Ecomfy controls, what depends on the agent and what depends on third parties (carriers, analytics engines, the prospect's phone), as the brief requires; TCPA, consent and DNC are covered explicitly.
- Every external claim has a source URL; a "Fuentes" list at the end; no unresolved TODOs.
- Control matrix, cost table and metrics table present; final answer fits one page.
- The owner can defend each recommendation: add a short "Qué preguntaría un evaluador" box per major section (for rehearsal, removable before delivery).

## Out of scope
Anything under `src/`, `web/`, `tools/`, `tests/`.
