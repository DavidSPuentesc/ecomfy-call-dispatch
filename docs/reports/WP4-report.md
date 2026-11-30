Status: VERIFIED

`bash scripts/verify.sh` (full mode) passed on this branch: build with `-warnaserror` and all 46 tests green. The API tests also passed 10 runs in a row (`scripts/verify.sh --repeat 10 --filter "FullyQualifiedName~Api"`). These tests use fakes, not Postgres, so Docker was not needed. Acceptance against the real WP2 + WP3 stack is still pending (see "Checks not run").

## What I did

- **REST endpoints** for every route in `docs/02-contracts.md`. Writes go through `IUseCase<TCommand,TResult>`. Reads go straight to `ICallRepository` / `IAgentRepository`, because there is no read use case.
- **Error mapping** in one place (`ApiResults.StatusFor`): 400 / 404 / 409 / 503, with the body `{ error: { code, message } }`. An unknown code returns 500 on purpose, so a missing mapping gets noticed.
- **Validation at the edge.** Bad JSON, a missing or null required field, an enum sent as a number (`"status": 1`), an unknown status, a non-GUID `callId`, or `limit` outside 1..1000 all return 400 `VALIDATION_ERROR` before any use case runs. This uses `RespectNullableAnnotations` + `RespectRequiredConstructorParameters` + `ThrowOnBadRequest`, plus a small middleware that turns `BadHttpRequestException` into the contract's error body.
- **Webhook** `POST /api/webhooks/telephony/{provider}`:
  - The provider is found through `IEnumerable<IProviderEventMapper>`. An unknown provider returns 404.
  - `SimulatedEventMapper` validates the payload.
  - `call.incoming` returns 201, or 200 with `duplicate: true` on a repeat.
  - `hangup` / `completed` for an unknown call return 202 and are logged.
  - Adding Twilio or Telnyx means writing one more mapper class and one more line in `AddTelephony`.
- **`SseHub`** (implements `IEventPublisher`):
  - Each subscriber gets a bounded `Channel` (256 messages). When it is full, `TryWrite` fails and the subscriber is dropped, so `Publish` never blocks.
  - Messages are routed using the table in the contracts' SSE section, and ids are global and increasing.
  - The stream subscribes **before** it reads the snapshot. An event in that window can arrive twice but is never lost.
  - The stream sends `: ping` after 15 s with no traffic.
- **`MetricsTicker`** (hosted service, every 500 ms): it publishes `metrics.tick` only if something changed and a dashboard is connected.
- **Latency marks t3 and t7:** `offer.sent` and `assigned.emitted` are recorded with `AppendEventsAsync` when the frame is actually written to the agent's stream. If recording fails, it is logged and the stream keeps running.
- **`SimulatedProvider : ITelephonyProvider`**: records every action. `ConnectAsync` waits `Dispatch:Telephony:Simulated:ConnectMs` (default 0).
- **`SweeperHostedService`**: every `Dispatch:SweepIntervalMs` it calls the `ExpireRinging` and `ReapStaleAgents` use cases. Errors are logged and the loop keeps running.
- **Demo toggle** `Dispatch:Demo:ArtificialClaimDelayMs`: when above 0, accept first reads the call naively, then waits, then claims. Startup **throws** in `Production` if the value is above 0 (tested).

## Route list

```
GET    /health
POST   /api/campaigns                         201 CampaignDto
GET    /api/campaigns                         200 CampaignDto[]
POST   /api/agents                            201 AgentDto (id, profile optional)
GET    /api/agents                            200 AgentDto[]
PATCH  /api/agents/{id}/status                200 AgentStatusChanged
POST   /api/agents/{id}/heartbeat             204
GET    /api/agents/{id}/snapshot              200 AgentSnapshotDto | 404
POST   /api/calls/{callId}/accept             200 { callId, agentId, status, assignedAt } | 409/404/503
POST   /api/calls/{callId}/reject             200 RejectOfferResult
POST   /api/calls/{callId}/ack                204
POST   /api/calls/{callId}/complete           200 CallEndedResult
GET    /api/calls?status=&campaignId=&limit=  200 CallDto[] (limit 1..1000, default 100)
GET    /api/calls/{callId}                    200 CallDto | 404
GET    /api/calls/{callId}/events             200 CallEventDto[] | 404
GET    /api/metrics/snapshot                  200 MetricsDto
POST   /api/webhooks/telephony/{provider}     201 | 200 duplicate | 200 (end events) | 202 unknown call | 400 | 404 provider
GET    /api/stream/dashboard                  text/event-stream (snapshot: { metrics, calls, agents })
GET    /api/stream/agents/{agentId}           text/event-stream (snapshot: AgentSnapshotDto) | 404
```

## Files touched

- `src/Dispatch.Api/`: `Program.cs`, `ApiEndpoints.cs`, `ApiResults.cs`, `WebhookEndpoints.cs`, `StreamEndpoints.cs`, `SweeperHostedService.cs`
- `src/Dispatch.Infrastructure/Realtime/`: `SseHub.cs`, `MetricsTicker.cs`, `RealtimeServiceCollectionExtensions.cs`
- `src/Dispatch.Infrastructure/Telephony/`: `SimulatedProvider.cs`, `SimulatedEventMapper.cs`, `TelephonyServiceCollectionExtensions.cs`
- `tests/Dispatch.Integration.Tests/Api/`: `ApiTestSupport.cs` (factory, use-case stubs, fake repositories, SSE reader), `EndpointTests.cs`, `WebhookTests.cs`, `SseHubTests.cs`, `SseStreamTests.cs`
- `docs/reports/WP4-report.md`

## How to run

```
bash scripts/verify.sh
dotnet test tests/Dispatch.Integration.Tests --filter "FullyQualifiedName~Api"
```

`dotnet run --project src/Dispatch.Api` starts the app, but write routes return 500 until WP3 registers the use cases, and reads return 500 until WP2 registers the repositories.

## Checks not run

- **Real-stack acceptance.** `sse_three_agent_clients_accept_one_gets_assigned_two_get_taken` currently runs with a first-wins stub for `AcceptOffer`. Its job here is to prove the SSE routing and delivery marks. After WP2 + WP3 merge, it needs to be rerun (or a WP7 copy written) against the real `AcceptOffer` + Postgres.
- **Endpoint tests against Postgres.** Once WP2 merges, the same endpoint tests should be repeated against Postgres.
- **The 15 s `: ping`.** No test covers it, because testing it would need a fake `TimeProvider` (a package that isn't allowed) or a real 15 s wait.
- **The sweeper loop and the `MetricsTicker` timer loop** are not tested. `MetricsTicker.TickAsync` is tested directly.
- **50 consecutive runs.** Only 10 were run.

## Assumptions

1. Use-case types the API resolves (WP3 must register exactly these closed types):
   `IUseCase<CreateCampaignCommand, CampaignDto>`, `<RegisterAgentCommand, AgentDto>`, `<SetAgentStatusCommand, AgentStatusChanged>`, `<HeartbeatCommand, Unit>`, `<ReceiveCallCommand, ReceiveCallResult>`, `<AcceptOfferCommand, AcceptOfferResult>`, `<RejectOfferCommand, RejectOfferResult>`, `<AckOfferCommand, Unit>`, `<CompleteCallCommand, CallEndedResult>`, `<HangupCommand, CallEndedResult>`, `<ProviderCompletedCommand, CallEndedResult>`, `<ExpireRingingCommand, IReadOnlyList<ExpiredCall>>`, `<ReapStaleAgentsCommand, ReapResult>`.
2. For an unknown `providerCallId`, the hangup and provider-completed use cases return `NOT_FOUND`. The API turns that into 202.
3. Rules for how WP3 publishes events to SSE:
   - `offer.created`, `call.taken`, `offer.cancelled` and `offer.expired` are published **once per agent**, with `DomainEvent.AgentId` set to that agent.
   - `call.assigned` carries `AgentId` = the winner.
   - Dashboard events reach every dashboard whatever their `AgentId`. If an event that goes to both streams is published once per agent, the dashboard gets it more than once. That is harmless, because each one just overwrites the same state.
   - `Data` is the JSON payload from the contract. If `Data` is null, the hub sends `{ callId, agentId, at }`.
4. Body for the end events: the contract gives no body for `reject`, `complete` and webhook `hangup`/`completed`, so they return the use-case result DTO as JSON.
5. The "read → wait → claim" demo window lives in the API (`ApiEndpoints` accept handler), not inside the repository transaction. So it shows a naive check-then-act losing to the atomic claim. It does not hold DB locks longer.

## Known limits

- The hub is in memory and runs on one node (as stated in the architecture docs).
- `SimulatedProvider.Actions` grows without a limit (marked `shortcut:` in the code).
- `RespectNullableAnnotations` also checks responses. If a repository returns `null` in a property declared non-nullable, the response becomes a 500 instead of quietly sending `null`. I left it that way on purpose.
- A `metrics.tick` lost to a repository error is not retried until the next state change.

## Requests

1. **Program.cs, WP3 registration (orchestrator, when WP3 merges).** Add WP3's registration call (for example `builder.Services.AddApplication()`) to `src/Dispatch.Api/Program.cs`. It must register the closed `IUseCase<,>` types listed in Assumptions 1. Scoped or singleton lifetimes both work.
2. **WP3 scope gap: provider `call.completed`.** WP3's package lists no use case for provider `call.completed`. The API needs `IUseCase<ProviderCompletedCommand, CallEndedResult>`; the port `ICallRepository.CompleteByProviderAsync` already exists.
3. **WP3 `SweeperService` (choose one).** WP3 is building a `SweeperService`. `SweeperHostedService` already calls the two sweep use cases directly. The orchestrator either keeps that or replaces the loop body with a call to `SweeperService`'s run-once method once its API is known.
4. **WP2 registration.** WP2's `AddPostgresInfrastructure` must register `ICallRepository` and `IAgentRepository`. Any migrator it adds as an `IHostedService` must live in a `Dispatch.*` namespace, because the API test factory removes those hosted services so the fake-based tests don't need a database.
5. **`.env.example` / contracts, new config key (orchestrator-owned files).** Add `Dispatch__Telephony__Simulated__ConnectMs=0`. WP4 asks for a "configurable simulated connect time", and the contracts' config list has no key for it.
6. **No conflict found** between the contracts, the architecture and WP4 that blocked any work.

## AI usage notes

- All code and tests were written by Claude (Opus 5.5) as the WP4 worker.
- What had to be corrected along the way:
  - A precedence bug (`a ?? b is { } x`). The compiler caught it.
  - The strict JSON binder made `POST /api/agents` require `id` and `profile`. The test `register_agent_without_id_is_valid_and_returns_201` caught it, and I fixed it with an API request record that has defaults.
  - I removed a pointless assertion from the slow-subscriber test.
  - In the test factory, I made sure WP3's future closed `IUseCase` registrations are removed. Otherwise they would silently take priority over the open-generic stub after the merge.
- Nothing was written by hand by the owner yet. What should be reviewed in particular:
  - the order in `StreamEndpoints.StreamAsync`: subscribe → snapshot → drain;
  - the routing tables in `SseHub`;
  - the Production guard on the demo delay.
