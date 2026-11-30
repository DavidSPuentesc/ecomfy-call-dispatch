Status: VERIFIED

Fix + wiring round, on top of `5c494d2` (main merged: WP1, WP2, WP3, WP5, WP8). `bash scripts/verify.sh` (full mode, Docker) passed: build with `-warnaserror`, Domain 16, Application 18, Simulator 12, Integration 68 tests, all green. The API tests (48, 3 of them on real Postgres) also passed 10 runs in a row (`scripts/verify.sh --repeat 10 --filter "FullyQualifiedName~Api"`).

## What changed in this round

1. **Review blocker fixed** (`docs/reports/WP4-review-claude.md`). `SweeperHostedService` and `MetricsTicker` now catch with `when (!stoppingToken.IsCancellationRequested)`: only host shutdown ends the loop; a timeout inside a sweep is logged and the next tick runs. The same pattern was applied to the delivery-mark catch in `StreamEndpoints.RecordDeliveryAsync` (request token).
2. **SseHub ordering comment.** Two concurrent `Publish` calls can write their frames in either order, so ids are unique but not always increasing on the wire. Harmless: no `Last-Event-ID` replay, and each event overwrites state.
3. **Use cases registered in `Program.cs`**, one explicit line per `IUseCase<,>` interface (scoped). `CompleteCall` is registered twice: for `CompleteCallCommand` and for `ProviderCompletedCommand` (resolves old request 2). `ExpireRinging`, `ReapStaleAgents` and `SweeperService` are registered as concrete types, because only the sweeper uses them and no route does.
4. **`SweeperHostedService` now calls `SweeperService.TickAsync`** every `Dispatch:SweepIntervalMs` (resolves old request 3). One scope per tick.
5. **Postgres-backed API tests** (`tests/Dispatch.Integration.Tests/Api/PgApiTests.cs`). `PgApiFactory` is `WebApplicationFactory<Program>` over the shared `PgFixture` container (`[Collection("postgres")]`). It swaps in the fixture's `NpgsqlDataSource` (already migrated) and a per-test `FakeClock` from `fixture.NewWorld()`, and removes the `Dispatch.*` hosted loops. Everything else is the real composition root.
   - `sse_three_agent_clients_accept_one_gets_assigned_two_get_taken`, **now on the real stack**: 3 agents created over REST, 3 real SSE streams, call injected through the webhook, 3 accepts released by a `Barrier`. It asserts one 200 and two 409 `ALREADY_TAKEN`, the SQL invariants (`World.AssertSingleWinnerAsync`), `call.assigned` to the winner, `call.taken` to each loser, and the t3/t7 marks in `call_events` (3 `offer.sent`, 1 `assigned.emitted` for the winner).
   - `webhook_duplicate_then_accept_then_complete_frees_the_agent`: 201 then 200 `duplicate` with the same `callId` and one row in `calls`, then accept, complete, `GET /calls/{id}` = `COMPLETED`, agent back to `AVAILABLE`, `call.assigned` in `/events`.
   - `sweeper_tick_expires_a_ringing_call_after_the_ring_timeout`: advances the fake clock past the ring timeout, runs `SweeperService.TickAsync` from the app's DI, and the call becomes `UNANSWERED`. This proves the wiring that the hosted loop uses.
6. **Fake-based tests.** The stub version of the three-agent test was deleted: the real one replaces it. The other fake tests stay, because they cover things the real stack makes hard to reach: validation and 400 bodies, mapping of every error code (including 503), webhook 202 for an unknown call, slow-subscriber drop, hub routing tables, and the Production guard on the demo delay.
7. **`TestData.UntilAsync`.** The delivery marks are written *after* the frame is flushed, so a test that reads the frame cannot await them. The helper yields and re-checks until the condition holds (no sleep; the 30 s token only makes a hang fail fast). This also fixes a latent race in the old stub test, which checked the marks right after reading the frames.
8. **`Dispatch__Telephony__Simulated__ConnectMs`** was already read by `AddTelephony` (`Dispatch:Telephony:Simulated:ConnectMs`, default 0) and is now in `.env.example`. No change was needed.

## Route list

Unchanged from the previous round (see `docs/02-contracts.md`); every write route now reaches the real WP3 use case.

## Files touched (this round)

- `src/Dispatch.Api/Program.cs`, `src/Dispatch.Api/SweeperHostedService.cs`, `src/Dispatch.Api/StreamEndpoints.cs`
- `src/Dispatch.Infrastructure/Realtime/MetricsTicker.cs`, `src/Dispatch.Infrastructure/Realtime/SseHub.cs`
- `tests/Dispatch.Integration.Tests/Api/PgApiTests.cs` (new), `ApiTestSupport.cs`, `SseStreamTests.cs`
- `docs/reports/WP4-report.md`

## How to run

```
bash scripts/verify.sh
dotnet test tests/Dispatch.Integration.Tests --filter "FullyQualifiedName~Api"     # needs Docker for PgApiTests
docker compose up -d --wait db && dotnet run --project src/Dispatch.Api
```

## Checks not run

- **The 15 s `: ping`** is still untested (would need a fake `TimeProvider` package or a real 15 s wait).
- **The `PeriodicTimer` loops themselves** (sweeper and metrics) are not tested; their bodies are (`SweeperService.TickAsync` on the real stack, `MetricsTicker.TickAsync` directly).
- **50 consecutive runs**: 10 were run for the API tests. The full 200-iteration race belongs to WP2/WP7 and was not rerun here.
- **Manual `dotnet run` smoke test** against the compose database was not done; the tests boot the same `Program` with `WebApplicationFactory`.

## Assumptions

1. Use cases are scoped. They hold no state and the repositories and `SseHub` are singletons, so singleton would also work; scoped matches the request lifetime and costs nothing.
2. `SweeperService.TickAsync` discards the sweep results, so the hosted service no longer logs a returned error code (the old loop did). Exceptions are still logged.
3. Rules for how WP3 publishes events to SSE: unchanged from the previous round. The real-stack test confirms that `offer.created`, `call.assigned` and `call.taken` reach the right agent streams.

## Known limits

- The hub is in memory and runs on one node (as stated in the architecture docs).
- `SimulatedProvider.Actions` grows without a limit (marked `shortcut:` in the code).
- On the wire, SSE ids can arrive out of order under concurrent publishes (see the comment in `SseHub.Publish`).
- `RespectNullableAnnotations` also checks responses: a repository `null` in a non-nullable property becomes a 500.

## Requests

1. Old requests 1 (use case registration), 2 (provider `call.completed`), 3 (sweeper), 4 (WP2 registration) and 5 (`ConnectMs` key) are **resolved**. No new request.
2. **No conflict found** between the contracts, the architecture and WP4.

## AI usage notes

- All code and tests in this round were written by Claude (Opus 5.5) as the WP4 worker.
- What had to be corrected along the way:
  - My first draft of `PgApiTests` had a garbage expression where the campaign id should be. I caught it before building and replaced it with a variable.
  - I first registered forwarding `IUseCase<ExpireRingingCommand,…>` / `IUseCase<ReapStaleAgentsCommand,…>` interfaces, then removed them: nothing resolves them anymore.
  - While writing the real-stack test I found that the delivery marks are appended after the flush, so asserting them right after reading a frame is a race. The old stub test had the same latent flake. `UntilAsync` fixes both.
- Nothing was written by hand by the owner yet. What should be reviewed in particular:
  - the explicit use case registration list in `Program.cs` (`CompleteCall` twice);
  - `PgApiFactory`: which services it swaps (data source, clock) and which it removes (hosted loops), and why that is still "the real stack";
  - the catch filter `when (!stoppingToken.IsCancellationRequested)`.
