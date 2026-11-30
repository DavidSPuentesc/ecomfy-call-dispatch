Status: VERIFIED

## Trabajo realizado

Ronda 1 (Codex, `bf54dd0`): los doce casos de uso de WP3, uno por archivo (recepción, aceptación, rechazo, cuelgue, finalización por agente y por proveedor, expiración, reaper, estado manual, registro, campañas, heartbeat y ack), el helper de publicación, el sweeper, los fakes y las pruebas. Validan entradas, delegan la transacción al repositorio y publican eventos solo después de un retorno exitoso.

Ronda 2 (Claude, corrección tras `docs/reports/WP3-review-claude.md`):

- **Bloqueante 1, sweeper.** Se eliminaron `RunAsync` y `_lastSweep`. `SweeperService.TickAsync` ejecuta siempre la expiración y después los barridos de agentes. El temporizador (`Dispatch:SweepIntervalMs`), la captura y el log de excepciones quedan en el hosted service de WP4, así un fallo del repositorio ya no detiene el sweeper y la deriva del timer no salta ticks. El constructor queda en `(ExpireRinging, ReapStaleAgents)`.
- **Bloqueante 2, recepción.** `offer.created` se publica primero, por cada agente ofertado, con datos del comando y del resultado. Después se lee `GetCallAsync(…, ct)` para `call.created`/`call.ringing`. Si esa lectura falla, los agentes ya recibieron la oferta.
- `call.no_agent` usa el `EndedAt` de la llamada confirmada, no la hora de publicación.
- Se quitaron los `if` redundantes de `AckOffer`, `CreateCampaign` y `RecordHeartbeat`.
- Fake: `End` solo devuelve `AgentId` cuando de verdad liberó al agente.
- Pruebas nuevas, escritas antes del código: `accept_fans_out_assigned_taken_and_cancels_winner_other_offers` (`call.assigned` con callId y agentId para ambos streams, `call.taken` y `offer.cancelled` para cada perdedor, `offer.cancelled` en las otras ofertas del ganador), `offers_are_published_even_if_the_post_commit_read_fails`, `no_agent_event_uses_the_committed_end_time`. `sweeper_tick_uses_monotonic_interval` pasa a llamarse `sweeper_tick_always_sweeps_and_is_idempotent` y comprueba que dos ticks seguidos, sin tiempo transcurrido, barren los dos.

## Archivos tocados (ronda 2)

- `src/Dispatch.Application/SweeperService.cs`, `ReceiveCall.cs`, `AckOffer.cs`, `CreateCampaign.cs`, `RecordHeartbeat.cs`
- `tests/Dispatch.Application.Tests/LifecycleTests.cs`, `Support/InMemoryRepositories.cs` (ganchos `AfterCommit` y `FailReads`, y la corrección de `End`)
- `docs/reports/WP3-report.md`

## Cómo ejecutarlo

`bash scripts/verify.sh` (completo) o `bash scripts/verify.sh --unit --repeat 50`. WP4: registrar `SweeperService` y llamar a `TickAsync` desde un `BackgroundService` con `PeriodicTimer(SweepIntervalMs)`, con try/catch y log en cada tick y una sola instancia.

## Verificación

- `bash scripts/verify.sh` (completo) en este worktree: build con 0 advertencias y 0 errores; `Dispatch.Application.Tests` 18/18 en verde; `verify OK`. Domain.Tests e Integration.Tests todavía no tienen pruebas en esta rama ("No test is available"), así que no se ejercitó Postgres.
- `bash scripts/verify.sh --unit --repeat 50`: 50 de 50 corridas con 18/18 en verde, 0 fallos, `verify OK`, código de salida 0.
- No se ejecutó: el merge de prueba con `main` ni integración real contra PostgreSQL (le corresponden a WP2/WP7 y al orquestador).

## Supuestos

- Un retorno exitoso del repositorio significa que la transacción ya hizo commit.
- Si `GetCallAsync` lanza una excepción después del commit, el error se propaga: el proveedor reintenta, recibe un duplicado y no se vuelven a publicar ofertas. Las ofertas ya habían salido.

## Límites conocidos

- Sin outbox: si el proceso cae entre el commit y la publicación, se pierden notificaciones. La recuperación es el snapshot de reconexión.
- El fake es secuencial y usa 30/15/60 s fijos. No prueba locks.
- El commit `793fc14` contiene pruebas de recepción que solo pasan junto con `c7611a9`. La rama queda verde en `c7611a9`.

## Requests

- (Sigue abierta desde la ronda 1) Discrepancia entre arquitectura §6 (cada evento SSE lleva status) y el payload congelado de `offer.created` en `docs/02-contracts.md`. Se respetó el contrato. Afecta a WP3/WP4/WP6.
- (Sigue abierta, opcional) Incluir `CallDto`/`EndedAt` en `ReceiveCallResult` eliminaría la lectura posterior al commit. Afecta a WP2/WP3/WP4.
- WP4: el hosted service debe controlar el intervalo y capturar las excepciones por tick (ver arriba). `SweeperService` ya no recibe `IClock` ni `DispatchOptions`.

## AI usage notes

- Ronda 1: Codex generó todo el código. Su sandbox no podía compilar ni hacer commit; el orquestador hizo el commit.
- Ronda 2: Claude (worker) aplicó la revisión. Las pruebas nuevas se escribieron antes que el código de producción, pero no se ejecutaron en rojo antes de corregir (la compilación tarda unos 2,5 min). El verde sí se observó. La correctitud de los bloqueantes la sostienen las pruebas nuevas y la revisión del diff, no un ciclo rojo→verde observado.
