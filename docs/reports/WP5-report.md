Status: VERIFIED

`bash scripts/verify.sh` (completo) y `--unit` pasan en este worktree: build sin warnings, 12/12 pruebas del simulador. **Ojo**: en esta rama Domain/Application no tienen pruebas todavía y la API (WP4) no está integrada, así que `load`, `simulate`, `demo-race` y `check-invariants` **no se han ejecutado de punta a punta** contra un servidor real. No hay números de carga.

## Ronda de correcciones (review `WP5-review-claude.md`, commit revisado 05229ea)

Bloqueantes:
1. **Pruebas en `dotnet test`.** Eliminados `tools/Dispatch.Simulator/SimulatorTests.cs` y el comando `self-test`. Nuevo `tests/Dispatch.Simulator.Tests/SimulatorTests.cs` con xUnit y `Assert` plano: `simulator_same_seed_same_decisions`, semilla distinta cambia decisiones, límites de retardo por perfil, jitter, `manual` siempre `skip`, `disconnect-rate=1`, hash estable `Bot.DecisionSeed` (valor fijado, distinto por agente y por semilla), segmentos de latencia y percentil nearest-rank.
2. **Latencia del servidor separada del think time.** Nuevo `Segments.cs`: lee `GET /api/calls/{id}/events` y calcula por llamada
   - `dispatch` = `call.received` -> `offers.created`
   - `claim` = `accept.received` **del ganador** (agente de `call.assigned`) -> `call.assigned`; los `accept.received` de perdedores se ignoran.

   El reporte imprime p50/p95/p99 de `dispatch`, `claim` y `endToEnd` (`assignedAt - receivedAt`), este último etiquetado "INCLUDES simulated bot think time". JSON: `endToEndP50Ms…`, `dispatchP50Ms…`, `claimP50Ms…`. Los eventos se leen después de detener el cronómetro, así que no afectan al throughput.

No bloqueantes:
- Un heartbeat fallido ahora suma a `Errors` en lugar de lanzar (antes escapaba del `finally` de reconexión y abortaba toda la ejecución).
- El reporte incluye `os` (`RuntimeInformation.OSDescription`) y `architecture`, y una línea `Machine:` en consola.
- La etiqueta de throughput dice que incluye el polling de `GET /api/calls/{id}`.
- Este informe se actualizó.

## Archivos tocados en esta ronda

`tools/Dispatch.Simulator/{Segments.cs (nuevo), Runner.cs, Bot.cs, Program.cs}`, borrado `tools/Dispatch.Simulator/SimulatorTests.cs`, nuevo `tests/Dispatch.Simulator.Tests/SimulatorTests.cs`, este informe. Nada fuera de WP5.

## How to run

```bash
bash scripts/verify.sh --unit                       # pruebas del simulador, sin Docker
dotnet run --project tools/Dispatch.Simulator -- demo-race --agents 3 --base-url http://localhost:5000
dotnet run --project tools/Dispatch.Simulator -- simulate --agents 20 --rate 5/s --duration 60 --seed 42 --profiles fast,slow,selective,unstable,manual
export ConnectionStrings__Postgres='Host=localhost;Port=5432;Database=dispatch;Username=dispatch;Password=<local>'
dotnet run -c Release --project tools/Dispatch.Simulator -- load --calls 500 --agents 500 --seed 42 --warmup 50 --json base.json
dotnet run -c Release --project tools/Dispatch.Simulator -- load --calls 500 --agents 50  --seed 42 --warmup 50 --json saturation.json
dotnet run -c Release --project tools/Dispatch.Simulator -- load --agents 50 --seed 42 --ramp 500,1000,2000,5000 --json ramp.json
dotnet run --project tools/Dispatch.Simulator -- load --calls 500 --agents 50 --seed 42 --dup-webhook-rate 0.1 --disconnect-rate 0.05 --notify-jitter-ms 200
dotnet run --project tools/Dispatch.Simulator -- check-invariants
```
En PowerShell usar `$env:ConnectionStrings__Postgres`. Para el README citar `dispatch`/`claim` como coste del servidor; `endToEnd` incluye el retardo simulado del bot (100-500 ms en `fast`).

## Comprobaciones no ejecutadas

- E2E de `load`/`simulate`/`demo-race`: la API (WP4) no está mergeada en esta rama.
- `check-invariants` contra PostgreSQL real, y su salida 1 tras corromper datos a mano.
- Las tres corridas de 500 llamadas (base y saturación) para el README.

## Supuestos y límites conocidos

- `GET /api/calls/{id}/events` devuelve un **array JSON** de `{ type, agentId, at, payload }` (el contrato dice "eventos con…" sin fijar el envoltorio). Si WP4 lo envuelve en un objeto, `Segments.From` falla con excepción, no da números falsos.
- Se asume que WP4 registra `agentId` en `accept.received` y `call.assigned`; sin él, `claim` sale `null` (no inventado).
- El valor fijado en `decision_seed_is_stable_across_processes` (1993760628) se tomó de la propia implementación; protege contra regresiones, no se verificó con un cálculo independiente.
- Lo demás de la ronda anterior sigue vigente: campaña y agentes nuevos por ejecución (no hay contrato de borrado); sin cadena SQL el reporte dice `sqlChecked=false`; la consulta SQL revisa toda la base; memoria = límite disponible para .NET.

## Requests

1. Fijar en `docs/02-contracts.md` que `GET /api/calls/{id}/events` devuelve un array y que `accept.received`/`call.assigned` llevan `agentId` (WP4 y WP5 dependen de ello).
2. Tras integrar WP4: correr `demo-race`, `check-invariants` (antes y después de corromper datos) y las variantes de 500 llamadas tres veces; pasar los JSON a WP9 para el README.
3. (Pendiente de la ronda anterior) arquitectura §6 dice que cada evento SSE lleva `status`, el contrato v1 no; el simulador sigue el contrato.

## AI usage notes

Codex generó el simulador (05229ea) sin poder compilar. En esta ronda Claude (worker WP5) aplicó la review: movió la prueba a xUnit, extrajo `Bot.DecisionSeed` para poder probar el hash, añadió `Segments` (lectura de `call_events` vía API) y separó latencia de servidor y think time, capturó errores de heartbeat y añadió OS/arquitectura. Corrección durante la ronda: el valor fijado del hash era un marcador; la primera ejecución falló y se sustituyó por el valor real.
