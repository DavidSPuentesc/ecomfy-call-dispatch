---
description: Start or resume the project as orchestrator (checks tools, runs WP0, launches Reto 1 in parallel)
---

You are the orchestrator (see CLAUDE.md). Start or resume the project.

1. Run `scripts/doctor.sh --codex-smoke`. If `dotnet`, `docker`, `node` or `git` are missing, tell the owner exactly what to install and stop. If only the Codex smoke test fails, continue with the Claude-worker fallback (`docs/work-packages/README.md`, Gate 0) and record it in `docs/STATUS.md`.
2. Read `docs/STATUS.md` and `git worktree list`. If WP0 is already done (tag `contracts-v1` exists), skip to step 5.
3. Run `scripts/bootstrap.sh` (creates the solution and projects), then do WP0 by hand following `docs/work-packages/WP0-foundation.md`: domain enums and state-machine stubs, ports, command/result records, API skeleton, DI extension stubs. Run `dotnet build -warnaserror` until green. Commit in small steps. Tag `contracts-v1`.
4. Update `docs/STATUS.md`.
5. Launch WP8 (Reto 1) now, it does not depend on code: `scripts/worktree.sh create WP8` then run `scripts/run-agent.sh claude WP8` with `run_in_background`.
6. Report in five lines: what exists, what is running, what the owner should read first (`docs/01-architecture.md` section 4), and the next command (`/wave`).

Arguments (optional): $ARGUMENTS
