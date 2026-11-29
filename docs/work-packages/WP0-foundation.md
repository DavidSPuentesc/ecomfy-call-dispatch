# WP0 — Foundation and contracts

Owner: orchestrator (sequential, on `main`). Gate: tag `contracts-v1`.

## Goal
Everything other packages need to start without touching shared files.

## Scope
1. Run `scripts/bootstrap.sh`: creates `Dispatch.sln` and projects with `dotnet new` (so `.csproj` files are valid by construction): `src/Dispatch.{Domain,Application,Infrastructure,Api}`, `tools/Dispatch.Simulator`, `tests/Dispatch.{Domain,Application,Integration}.Tests`; project references follow AGENTS.md section 3; `web/` via Vite React TS.
2. `Directory.Build.props` (nullable, `TreatWarningsAsErrors`, implicit usings), every package any WP needs declared once in the `.csproj` files by the bootstrap script (Npgsql, Dapper, xUnit stack, Microsoft.AspNetCore.Mvc.Testing, Testcontainers.PostgreSql; no assertion library, use xUnit `Assert`), `global.json` (roll forward), `.editorconfig`, and review the provided `.gitignore`, `.env.example`, `docker-compose.yml` (Postgres 16, tmpfs data, healthcheck).
3. Infrastructure `.csproj` embeds `db/migrations/*.sql` as resources.
4. Domain: enums (`CallStatus`, `AgentStatus`, `OfferStatus`), `static class CallStateMachine` / `OfferStateMachine` / `AgentStateMachine` with the agreed signatures (bodies `throw new NotImplementedException()` until WP1), domain errors, domain event records.
5. Application: all ports from `docs/01-architecture.md` section 2, use case interfaces and command/result records (`ReceiveCallCommand`, `AcceptOfferCommand`, ...), error codes from `docs/02-contracts.md`.
6. Api: `Program.cs` skeleton with health endpoint only; DI extension stubs `AddPostgresInfrastructure`, `AddRealtime`, `AddTelephony` (empty, owned by WP2/WP4 later).
7. `FakeClock` in a shared test utility project location agreed in the skeleton (`tests/Dispatch.Application.Tests/Support/` owned by WP3).
8. Freeze `docs/02-contracts.md`, `docs/01-architecture.md`, SQL migration. Commit and `git tag contracts-v1`.

## Acceptance
- `dotnet build -warnaserror` passes on a clean clone; `docker compose up -d --wait db` works; `dotnet test` runs (zero tests is fine).
- Every package's owned paths exist as empty folders with `.gitkeep`.
- No worker needs to edit a shared file to begin.

## Out of scope
Any behavior. This package contains no business logic.
