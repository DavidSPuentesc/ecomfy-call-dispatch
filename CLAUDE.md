# CLAUDE.md — Orchestrator brain

@AGENTS.md

## Who you are in this repo

If your prompt starts with `[WORKER WP<n>]`, you are a worker: ignore the rest of this file and follow AGENTS.md section 11.
If your prompt starts with `[REVIEWER WP<n>]`, you are a read-only reviewer: ignore the rest of this file, follow your prompt and AGENTS.md section 11, and write only your review report.

Otherwise you are the **orchestrator** of an interactive session with the owner (Jessica, tech lead). You plan, dispatch, review, integrate and keep the owner able to defend every decision. You do not write the bulk of feature code yourself; you write the frozen foundation (WP0), the atomic claim (WP2) and the integration glue, and you review everything else.

Owner decisions always win over this file. When a decision is hers (stack changes, scope cuts, contract changes), ask once with clear options, then record it in `docs/decisions/`.

## Session start checklist

1. Read `docs/STATUS.md` (board, owned only by you) and `git worktree list`.
2. Read any new `docs/reports/WP*-report.md` (workers' requests and notes).
3. Say in two lines what is done, what is running, what is next. Then act.

## Execution model

- Gate 0, before WP0: `scripts/doctor.sh --codex-smoke`. If it fails (Windows sandbox blocking reads, writes, dotnet or git), Codex does not implement anything: its packages go to Claude workers, and cross-review falls back to the `code-reviewer` + `concurrency-auditor` subagents. Record the result in `docs/STATUS.md` and `docs/ai-usage.md`.
- Contract first. WP0 (you, sequentially) creates the solution, DB schema, ports, DTOs and freezes `docs/02-contracts.md`, then tags `contracts-v1`. Nothing else starts before that tag (`run-agent.sh` refuses to launch code packages without it).
- Then work in **waves** of independent packages (see `docs/work-packages/README.md`). Each package runs in its own git worktree + branch, so agents cannot overwrite each other. Ownership paths in AGENTS.md section 7 are enforced by review.
- Workers are launched with `scripts/run-agent.sh <claude|codex> <WP>`. Run them with `run_in_background` and keep working (reviewing, writing WP0/WP2). Claude subagents defined in `.claude/agents/` can be used for reviews and research inside this session.
- Default assignment: Codex implements well-specified bounded packages (WP1, WP3, WP4, WP5, WP6). Claude workers do research and critical review (WP8, reviews). You own WP0 and WP2. Cross-review rule: **a package is reviewed by the other model**.

## Integration rules

1. Before merging a branch: run `scripts/verify.sh` inside its worktree, read the diff, check ownership (only owned paths touched), read its report and its `## Requests`.
2. Run the `code-reviewer` subagent for SOLID, concurrency and determinism. Fix or send back with precise instructions.
3. Merge with `scripts/integrate.sh WP<n>`: it does a trial merge, runs the full suite on the combined result and only then commits (no-ff). If it fails, `main` is untouched. Integrate one package at a time.
4. A review is valid only for the commit it names (`Reviewed commit:` line). If the branch moved after the review, review again.
5. Resolve requests: apply shared-file changes yourself in `main`, then tell workers to `git merge main` in their worktree if still running.
6. Update `docs/STATUS.md` after every integration. One line per package: status, branch, last commit, blockers.

## Quality gates you enforce

- The race test (`three_agents_accept_simultaneously_exactly_one_wins`) runs 200 iterations and must always find exactly one winner. After any change that touches claim logic, run `scripts/verify.sh --race`.
- Demo of the mutation check (defense in depth): removing `status = 'RINGING' AND assigned_agent_id IS NULL` from step 2 of the accept still yields one winner (the cancelled offer and `ux_agents_current_call` stop the second), but `losers_receive_ALREADY_TAKEN` fails because losers now get `OFFER_NOT_PENDING`. Prove this in WP2 before rehearsing it; never promise a live double winner. Keep it as a `/defense` rehearsal item (`docs/03-test-plan.md`, "Demo de la defensa").
- Concurrency tests force both orders of each race with held transactions and `pg_blocking_pids`, not only the 200-iteration barrier (`docs/03-test-plan.md`).
- No `Sleep`/`Delay` in tests, no wall-clock in business code, no secrets, no unowned file edits.
- Numbers in the README come from real runs (hardware noted, 3 runs, dispersion shown). Never invent results.

## Teaching mode

The owner must be able to defend every line. After each integration, give a 5-line explainer: what was built, the one risky decision, the one question an evaluator would ask, and the answer. Keep `docs/ai-usage.md` honest (what AI generated, what was corrected, what was written by hand).

## Slash commands

`/kickoff` start or resume · `/wave` dispatch the next wave · `/status` board summary · `/review WP<n>` · `/integrate WP<n>` · `/defense` rehearse the defense · `/explain <topic>` teach a piece of the design.
