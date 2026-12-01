# Ecomfy Call Dispatch

MVP de distribución de llamadas en tiempo real para la prueba técnica de Ecomfy (Reto 2), más el documento estratégico de contactabilidad (Reto 1).

Un proveedor de telefonía simulado envía una llamada entrante por webhook. El sistema la ofrece **a la vez a todos los agentes elegibles y disponibles** (ring-all). **El primero que la reclama gana**; los demás reciben "ya tomada" y sus ofertas se cancelan. La garantía de un solo ganador vive en PostgreSQL (transacción con compare-and-swap e índices únicos), no en el frontend ni en memoria.

| Documento | Contenido |
|---|---|
| [`docs/reto1/02-documento.md`](docs/reto1/02-documento.md) | Reto 1: diagnóstico, propuesta, proveedores, costos, métricas y la respuesta de una página (sección 12) |
| [`docs/01-architecture.md`](docs/01-architecture.md) | Arquitectura, estados, transacción de aceptación, orden de locks |
| [`docs/02-contracts.md`](docs/02-contracts.md) | API REST, webhook y eventos SSE |
| [`docs/03-test-plan.md`](docs/03-test-plan.md) | Plan de pruebas y técnicas de determinismo |
| [`docs/decisions/`](docs/decisions/) | ADRs |
| [`docs/load/2026-11-30/`](docs/load/2026-11-30/README.md) | Corridas reales de carga (JSON del simulador) |

---

## 1. Stack y por qué

| Pieza | Elección | Razón |
|---|---|---|
| Backend | .NET 10, ASP.NET Core minimal APIs, C# con nullable y warnings como errores | Tipado fuerte, DI integrada, `Channel<T>` para fan-out sin bloqueos ([ADR-003](docs/decisions/ADR-003-dotnet-sse.md)) |
| Datos | PostgreSQL 16, Npgsql + Dapper con **SQL explícito** | El claim atómico queda visible y defendible; un ORM lo esconde. Sin Redis: una sola fuente de verdad ([ADR-001](docs/decisions/ADR-001-postgres-sin-redis.md)) |
| Tiempo real | Server-Sent Events hacia el cliente, `POST` para aceptar/rechazar | Unidireccional, HTTP normal, reconexión automática; el accept devuelve 200/409 claro ([ADR-003](docs/decisions/ADR-003-dotnet-sse.md)) |
| Pruebas | xUnit con `Assert` plano, Testcontainers (Postgres real), `FakeClock`, barreras | Carreras reales contra la base, sin `Sleep`, repetibles |
| Dashboard | Vite + React + TypeScript (`web/`) | Panel en vivo por SSE y panel de agente |
| Simulador | Consola .NET (`tools/Dispatch.Simulator`) | Webhooks, bots de agentes con semilla, carga y verificación de invariantes ([ADR-004](docs/decisions/ADR-004-agentes-simulados.md)) |

## 2. Requisitos

- .NET SDK 10 (`global.json` pide 10.0.100 o superior en la misma banda).
- Docker (Docker Desktop en Windows/macOS) para Postgres y para las pruebas de integración.
- Node 22.6 o superior (las pruebas web usan `node --experimental-strip-types`).
- Windows: los scripts `.sh` se ejecutan con Git Bash o WSL.

## 3. Cómo ejecutarlo

Todos los comandos se ejecutan desde la raíz del repositorio.

### 3.1 Base de datos

```bash
docker compose up -d --wait db
```

Postgres 16 en `localhost:5432` (usuario `dispatch`, base `dispatch`), datos en `tmpfs` (se borran al detener el contenedor). El compose fija `max_connections=150`: la API usa un pool de hasta 100 conexiones y con el valor por defecto de Postgres (100) la API podía ocuparlas todas y dejar sin conexión a `check-invariants` o a `psql`.

### 3.2 API

```bash
dotnet run --project src/Dispatch.Api
```

- Escucha en **http://localhost:5000** (perfil `http` de `launchSettings.json`, entorno `Development`).
- Las migraciones (`db/migrations/*.sql`) se aplican solas al arrancar.
- Con `--no-launch-profile` el entorno es `Production` y la dirección sale de `ASPNETCORE_URLS` (5000 por defecto). No cambia la lógica de negocio: solo se desactiva la página de errores de desarrollo y el retraso artificial de la demo (`Dispatch__Demo__ArtificialClaimDelayMs`) se rechaza al arrancar si no es 0.

### 3.3 Dashboard

```bash
npm --prefix web install
API_URL=http://localhost:5000 npm --prefix web run dev        # Git Bash / Linux / macOS
# PowerShell:  $env:API_URL="http://localhost:5000"; npm --prefix web run dev
```

Abre http://localhost:5173 (dashboard) y http://localhost:5173/agent/AGT-001 (panel de agente). Vite redirige `/api` a `API_URL` (por defecto `http://localhost:5000`). La interfaz está en inglés por defecto, con botón EN/ES. Con `?mock=1` la interfaz funciona sin backend (simulación en el navegador; no prueba nada de concurrencia).

**Controles de prueba (sección 03 del dashboard, solo en `Development`):**

- **Agente / Llamada entrante / Demo de carrera:** crean datos sin usar el simulador. El dashboard envía el heartbeat de los agentes que crea, mientras la pestaña siga abierta.
- **Reiniciar:** `POST /api/dev/reset` borra todas las tablas de negocio (solo se publica en `Development`).
- **Prueba simultánea:** N agentes y M llamadas a la vez. Con "aceptan automáticamente", 4 agentes distintos se disputan cada llamada en el mismo instante, cada ganador habla los segundos indicados y, al liberarse, toma las llamadas que siguen sonando (ofertas tardías). El registro muestra cuántas llamadas tuvieron 1 ganador, ninguno o 2+ (debe ser 0).
- **Pruebas de cuelgue:** cuelgue mientras suena (`ABANDONED`, aceptación tardía con 409 `CALL_EXPIRED`), cuelgue tras aceptar (`COMPLETED` con `caller_hangup`, agente libre) y carrera aceptar contra colgar en N rondas, con juez automático.
- **Tabla de llamadas:** botones *Colgar* (webhook `call.hangup`) y *Terminar* (el agente completa).

El navegador abre unas 6 conexiones por servidor: estas pruebas sirven para ver el comportamiento, no para medir carga. La carga real es `load` del simulador (sección 8).

### 3.4 Simulador

```bash
# carrera en vivo: 3 agentes aceptan a la vez, 1 gana, 2 reciben ALREADY_TAKEN
dotnet run --project tools/Dispatch.Simulator -- demo-race --agents 3 --base-url http://localhost:5000

# tráfico continuo con perfiles de bots
dotnet run --project tools/Dispatch.Simulator -- simulate --agents 20 --rate 5/s --duration 60 --seed 42 --profiles fast,slow,selective,unstable,manual

# carga de 500 llamadas (ver sección 7)
dotnet run -c Release --project tools/Dispatch.Simulator -- load --base-url http://localhost:5000/ --calls 500 --agents 50 --seed 42 --warmup 50 --json saturation.json

# invariantes por SQL sobre toda la base (necesita la cadena de conexión)
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=dispatch;Username=dispatch;Password=dispatch_dev"
# PowerShell: $env:ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=dispatch;Username=dispatch;Password=dispatch_dev"
dotnet run --project tools/Dispatch.Simulator -- check-invariants
```

El simulador imprime la semilla que usa. Banderas de caos: `--dup-webhook-rate 0.1 --disconnect-rate 0.05 --notify-jitter-ms 200`.

### 3.5 Pruebas (un solo comando)

```bash
dotnet test                       # todo; Testcontainers levanta su propio Postgres (Docker encendido)
bash scripts/verify.sh            # build con -warnaserror + todas las pruebas (+ build web si hay node_modules)
bash scripts/verify.sh --unit     # sin Docker: dominio, aplicación y simulador
bash scripts/verify.sh --race     # solo la carrera de 200 iteraciones (repositorio y HTTP)
bash scripts/verify.sh --repeat 50 --filter "FullyQualifiedName~Scenarios"   # determinismo
npm --prefix web test             # 14 pruebas del dashboard (node:test)
```

No hace falta `docker compose` para las pruebas: cada corrida crea un contenedor `postgres:16` desechable.

## 4. Configuración (`.env.example`)

`dotnet run` **no** lee archivos `.env`. `appsettings.json` ya trae los mismos valores por defecto, así que no hace falta configurar nada para correr en local. Para cambiar algo, exporta la variable en la terminal antes de `dotnet run` (ASP.NET Core la lee con `__` como separador).

| Variable | Defecto | Qué controla |
|---|---|---|
| `ConnectionStrings__Postgres` | `Host=localhost;Port=5432;Database=dispatch;Username=dispatch;Password=dispatch_dev;Maximum Pool Size=100` | Conexión y tamaño del pool de la API |
| `Dispatch__RingTimeoutSeconds` | 30 | Duración del timbre; al vencer, la llamada pasa a `UNANSWERED` |
| `Dispatch__HeartbeatTtlSeconds` | 15 | Sin heartbeat durante este tiempo, el agente `AVAILABLE` pasa a `OFFLINE` |
| `Dispatch__AssignedGraceSeconds` | 60 | Gracia para un agente `BUSY` sin heartbeat antes de que el reaper cierre su llamada como `FAILED` |
| `Dispatch__SweepIntervalMs` | 1000 | Cada cuánto corren la expiración, el paso a `OFFLINE` y el reaper |
| `Dispatch__Telephony__Provider` | `simulated` | Adaptador de telefonía (único implementado) |
| `Dispatch__Telephony__Simulated__ConnectMs` | 0 | Tiempo de conexión simulado del proveedor |
| `Dispatch__Demo__ArtificialClaimDelayMs` | 0 | Solo demo: retraso dentro del claim para mostrar que el lock lo resiste. La API se niega a arrancar en `Production` si no es 0 |
| `ASPNETCORE_URLS` | `http://localhost:5000` | Dirección de escucha con `--no-launch-profile` (el perfil por defecto ya usa 5000) |

La contraseña `dispatch_dev` es solo para el contenedor local. No hay secretos en el repositorio.

## 5. Arquitectura

Monolito modular en cuatro capas; las dependencias apuntan hacia adentro. El dominio no conoce a nadie; la infraestructura implementa los puertos de la aplicación. Diagramas completos (incluida la secuencia de tres accepts simultáneos): [`docs/diagrams/arquitectura.md`](docs/diagrams/arquitectura.md).

```mermaid
flowchart LR
    SIM["Simulador<br/>(webhooks + bots)"] -->|webhook / accept / heartbeat| API
    WEB["Dashboard + panel agente"] -->|POST| API
    API["Dispatch.Api<br/>REST, webhook, SSE, sweeper"] --> APP["Dispatch.Application<br/>casos de uso + puertos"]
    APP --> DOM["Dispatch.Domain<br/>estados puros"]
    INFRA["Dispatch.Infrastructure<br/>Postgres (Dapper), SseHub, SimulatedProvider"] -. implementa puertos .-> APP
    INFRA --> DB[("PostgreSQL 16")]
    API -->|SSE| WEB
    API -->|SSE| SIM
```

**El claim (corazón del sistema).** Una transacción `READ COMMITTED` con orden de locks fijo **agente -> llamada -> ofertas por `id`**, el mismo en todas las transacciones del sistema:

1. `SELECT ... FROM agents WHERE id=@a AND status='AVAILABLE' AND current_call_id IS NULL ... FOR NO KEY UPDATE` (0 filas: 409 `AGENT_NOT_AVAILABLE`).
2. `UPDATE calls SET status='ASSIGNED' ... WHERE id=@c AND status='RINGING' AND assigned_agent_id IS NULL AND ring_expires_at > @now` (0 filas: 409 `ALREADY_TAKEN` o `CALL_EXPIRED`).
3. Bloquear las ofertas pendientes por `id`, aceptar la propia (0 filas: 409 `OFFER_NOT_PENDING`), cancelar el resto.
4. Agente a `BUSY`, eventos en `call_events`, `COMMIT`. Los avisos SSE salen después del commit.

Los perdedores esperan el lock de la fila de `calls`; al commit del ganador, Postgres reevalúa el `WHERE` sobre la versión nueva y devuelve 0 filas. Detrás hay dos líneas más: índices únicos parciales (`ux_agents_current_call`, `ux_call_offers_one_accepted`, `ux_calls_one_active_per_agent`, ...) y la oferta ya cancelada. `40P01`/`40001` reintenta la transacción completa hasta 3 veces y luego responde 503, nunca 409. Detalle en [`docs/01-architecture.md`](docs/01-architecture.md) secciones 4 y 5.

**Ciclo de vida (supuestos, el enunciado los deja abiertos).** Timbre de 30 s; al vencer, `UNANSWERED`. El ganador queda `BUSY` hasta `complete` o `call.completed`. Cuelgue mientras suena: `ABANDONED` y ofertas `CANCELLED`; cuelgue ya asignada: `COMPLETED` con `end_reason=caller_hangup`. Sin agentes elegibles: `NO_AGENT_AVAILABLE` de inmediato. Desconexión antes de aceptar: a los 15 s sin heartbeat el agente pasa a `OFFLINE` y sus ofertas a `EXPIRED`; después de aceptar: la llamada sigue `ASSIGNED`, el agente aparece como `stale` y el reaper la cierra como `FAILED` a los 60 s.

## 6. Decisiones clave

| ADR | Decisión |
|---|---|
| [ADR-001](docs/decisions/ADR-001-postgres-sin-redis.md) | PostgreSQL con locks de fila como única fuente de verdad; sin Redis |
| [ADR-002](docs/decisions/ADR-002-ring-all-unico.md) | Solo ring-all; Round Robin y batch son "decisiones de no hacer" |
| [ADR-003](docs/decisions/ADR-003-dotnet-sse.md) | .NET + SSE (no WebSockets) + `POST` + SQL explícito |
| [ADR-004](docs/decisions/ADR-004-agentes-simulados.md) | Agentes comerciales simulados con bots deterministas, sin IA |
| [ADR-005](docs/decisions/ADR-005-for-no-key-update.md) | `FOR NO KEY UPDATE` en agentes y llamadas para evitar el deadlock con las llaves foráneas |
| [ADR-006](docs/decisions/ADR-006-corte-de-presencia-antes-del-lock.md) | El corte de presencia del accept se calcula antes del lock (decisión R2) |

## 7. Los seis escenarios obligatorios

Todos automatizados de punta a punta en `tests/Dispatch.Integration.Tests/Scenarios/` contra la aplicación real (composición de `Program.cs`, casos de uso, repositorios Postgres y hub SSE) sobre Postgres en Testcontainers. El tiempo solo avanza con `FakeClock`; los barridos se invocan a mano; el solapamiento se fuerza con barreras. Después de cada escenario, `InvariantChecker` revisa por SQL: como mucho una oferta `ACCEPTED` por llamada, como mucho una llamada `ASSIGNED` por agente, llamada asignada <-> `current_call_id` en ambos sentidos, `BUSY` si y solo si retiene una llamada, ninguna oferta `PENDING` en llamada que ya no suena ni para un agente no disponible.

| # | Escenario | Prueba | Qué demuestra |
|---|---|---|---|
| 1 | Dos o más agentes aceptan a la vez | `three_agents_accept_simultaneously_exactly_one_wins` (versión repositorio y versión HTTP) | 200 iteraciones, 3 a 10 agentes liberados por una `Barrier`: exactamente un 200, el resto 409 `ALREADY_TAKEN`, 0 reintentos, invariantes limpios en cada iteración. Más `losers_receive_ALREADY_TAKEN` y la versión con clientes SSE reales `sse_three_agent_clients_accept_one_gets_assigned_two_get_taken` |
| 2 | Alta concurrencia | `five_hundred_calls_with_seeded_bots_leave_zero_violations` + simulador `load` (sección 8) | 500 llamadas, 50 agentes, bots con semilla 42 (70 % aceptan, 15 % rechazan, 15 % ignoran, 10 % de cuelgues): todas terminan en estado terminal, cero violaciones, 0 reintentos |
| 3 | Desconexión antes de aceptar | `agent_disconnect_before_accept_offer_expires_and_others_can_win` | 16 s sin heartbeat: agente `OFFLINE`, su oferta `EXPIRED`, su accept tardío recibe 409 `AGENT_NOT_AVAILABLE`, otro agente gana |
| 3 | Desconexión después de aceptar | `disconnect_after_accept_keeps_assignment_and_marks_agent_stale` | Pasado el TTL la llamada sigue `ASSIGNED` y `staleAgents` sube; pasada la gracia de 60 s el reaper la cierra `FAILED` (`agent_lost`) y el agente queda `OFFLINE` |
| 4 | Latencia | `latency_points_t0_to_t7_exist_are_monotonic_and_feed_percentiles` | Las marcas t0-t7 existen una vez cada una, en orden, y alimentan los percentiles (sección 9) |
| 5 | Webhooks duplicados | `duplicate_webhook_sequential_creates_one_call`, `duplicate_webhook_concurrent_x10_creates_one_call` | 201 y luego 200 `duplicate: true` con el mismo `callId`; 10 webhooks idénticos a la vez: una sola llamada, un solo juego de ofertas |
| 6 | Ningún agente disponible | `no_eligible_agents_ends_as_NO_AGENT_AVAILABLE_with_event` | Con tres casi-candidatos (offline, otro producto, otra campaña): 201 `NO_AGENT_AVAILABLE`, sin ofertas, evento `call.no_agent`, métrica `noAgent` +1 |

Las carreras entre operaciones distintas se prueban **en los dos órdenes** con una transacción retenida y `pg_blocking_pids` (no solo con la barrera): `hangup_races_accept_exactly_one_outcome`, `accept_waiting_on_lock_rechecks_expiry_with_fresh_clock`, `crossed_accepts_on_two_calls_finish_without_deadlock`, `receive_call_never_offers_to_agent_that_went_busy_or_offline`, `heartbeat_vs_reaper_both_orders`, `complete_races_reaper_exactly_one_end`, `offline_sweep_races_accept_both_orders`, y los tres `*_without_deadlock`, que exigen cero reintentos.

**Prueba de mutación (defensa en profundidad).** Quitando `status = 'RINGING' AND assigned_agent_id IS NULL` del paso 2 del accept, sigue habiendo un solo ganador (la oferta del perdedor ya está cancelada), pero `losers_receive_ALREADY_TAKEN` falla porque el perdedor recibe `OFFER_NOT_PENDING`. Salida real en [`docs/reports/WP2-report.md`](docs/reports/WP2-report.md).

## 8. Carga: 500 llamadas (números reales)

Fuente: [`docs/load/2026-11-30/README.md`](docs/load/2026-11-30/README.md) y los JSON del simulador `saturation-1.json`, `saturation-2.json`, `saturation-3.json` en la misma carpeta. Ningún número de esta sección sale de otro lugar.

Comando (API en Release con `--no-launch-profile` y `ASPNETCORE_URLS=http://127.0.0.1:5000`, Postgres 16 en Docker con `max_connections=150`):

```bash
dotnet run -c Release --project tools/Dispatch.Simulator -- load --base-url http://127.0.0.1:5000/ --calls 500 --agents 50 --seed 42 --warmup 50 --json saturation-N.json
```

Máquina: Windows 11 (10.0.26200) x64, 8 CPUs lógicas, 16 GB RAM. API, Postgres (Docker Desktop) y simulador en la misma máquina. Telefonía simulada: no hay latencia de red real.

| Corrida | Asignadas | dispatch p50 / p95 / p99 ms | claim p50 / p95 / p99 ms | e2e p50 / p95 ms (incluye bot) | llamadas/s | ofertas/llamada | errores | reconexiones SSE | violaciones SQL |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 50 | 259.85 / 441.59 / 482.94 | 32.95 / 436.47 / 887.63 | 12316 / 13719 | 14.95 | 50 | 0 | 70 | 0 |
| 2 | 49 | 213.65 / 360.27 / 408.92 | 34.91 / 109.82 / 509.17 | 14732 / 16173 | 14.98 | 50 | 0 | 86 | 0 |
| 3 | 50 | 290.87 / 498.40 / 564.31 | 30.18 / 276.82 / 352.53 | 11573 / 13189 | 14.59 | 50 | 0 | 87 | 0 |

**Dispersión entre las 3 corridas.** dispatch p50 214-291 ms, p95 360-498 ms. claim p50 30-35 ms (estable), pero claim p95 110-436 ms y p99 353-888 ms (muy variable). Throughput 14.59-14.98 llamadas/s.

**Cómo leerlo.**
- **dispatch** = `call.received` -> `offers.created` y **claim** = `accept.received` del ganador -> `call.assigned` (t5 -> marca escrita dentro de la transacción; no es t5 -> t6 `claim.committed`). Ambos son marcas del servidor en `call_events`: es el **costo del servidor**. El claim incluye la espera de locks y de conexión del pool.
- **e2e** = `assignedAt - receivedAt` desde la API. **No es latencia del servidor**: incluye el tiempo de reacción simulado del bot (100-500 ms en el perfil `fast`) y, sobre todo, la cola de ofertas del bot: cada uno de los 50 bots recibe las 500 ofertas casi a la vez y las procesa en orden.
- **Es una prueba de saturación a propósito**: 500 llamadas simultáneas contra 50 agentes. Cada agente gana una y queda `BUSY`; las otras 450 terminan `UNANSWERED` a los 30 s (comportamiento definido). En la corrida 2 se asignaron 49 y quedaron 451 `UNANSWERED` (un agente no ganó ninguna llamada antes del vencimiento; la causa no se investigó). Cada corrida genera unas 25 000 ofertas (500 x 50).
- **Reconexiones SSE**: la ráfaga de 500 ofertas llena el buffer de 256 mensajes por suscriptor; el servidor corta ese stream (diseño de WP4) y el bot reconecta y recupera sus ofertas pendientes con el snapshot. Cero errores y cero violaciones de invariantes en las tres corridas.
- **El claim p99 varía mucho.** Hipótesis (no medida): compite con la ráfaga de ofertas por el pool de 100 conexiones. Se confirmaría con los `wait_event` de `pg_stat_activity` durante la corrida.
- `llamadas/s` usa un cronómetro monotónico e incluye el polling del cliente a `GET /api/calls/{id}`.

**Qué no se midió.** La variante base 500 llamadas / 500 agentes y la rampa (`--ramp 500,1000,2000,5000`) que pide `docs/03-test-plan.md` no se ejecutaron; no hay números de punto de quiebre. Tampoco hay latencia de red real (telefonía simulada, todo en una máquina).

## 9. Latencia: dónde se toma cada marca (escenario 4)

Todas las marcas se guardan en `call_events` con la hora de `IClock` (reloj de pared del servidor, nunca `now()` de SQL). Una consulta `percentile_cont` sobre ellas da p50/p95/p99 por tramo; `GET /api/calls/{id}/events` las expone.

| Marca | Evento | Dónde se toma (código) |
|---|---|---|
| t0 | `call.received` | hora de entrada del webhook, guardada dentro de la transacción de recepción (`PgCallRepository.ReceiveCallAsync`) |
| t1 | `call.persisted` | justo después del `INSERT ... ON CONFLICT DO NOTHING` |
| t2 | `offers.created` | después de bloquear candidatos (`FOR SHARE`), justo antes de insertar las ofertas |
| t3 | `offer.sent` (por agente) | al escribir y vaciar el frame SSE de `offer.created` en el stream del agente (`StreamEndpoints`) |
| t4 | `offer.delivered` (opcional) | `POST /api/calls/{id}/ack` del cliente |
| t5 | `accept.received` | hora de entrada del `POST .../accept`, guardada dentro de la transacción del claim |
| t6 | `claim.committed` | después del commit del claim (`AcceptOffer`) |
| t7 | `assigned.emitted` | al escribir el frame SSE de `call.assigned` al agente ganador |

Tramos útiles: t0->t2 = dispatch (servidor), t2->t3 = entrega SSE, t3->t4 = red + cliente, t4->t5 = decisión humana o del bot, t5->t6 = claim (locks + pool), t6->t7 = publicación.

**Cómo optimizar, según el tramo que crezca.**
- t0->t2 (dispatch): un solo `INSERT ... SELECT unnest(...)` ya crea todas las ofertas; el siguiente paso sería un índice que cubra la elegibilidad (campaña + producto + estado) y limitar ring-all a N agentes por llamada si la cola de ofertas crece.
- t2->t3: la ráfaga satura el buffer de 256 por suscriptor (reconexiones en la tabla de carga). Opciones: buffer mayor, agrupar ofertas por agente, o no ofrecer llamadas a un agente que ya tiene muchas pendientes.
- t5->t6: hipótesis (no medida): domina la espera por el pool de conexiones durante la ráfaga (claim p99 hasta 888 ms con p50 ~33 ms). Opciones: separar un pool o un límite de concurrencia para los claims, medir `pg_stat_activity` para confirmar la espera, y transacciones más cortas.
- Medir siempre por tramo, nunca solo el e2e: el e2e de la tabla mide al bot, no al servidor.

## 10. Escalar a varias instancias (propuesto, no implementado)

- **Correctitud:** no cambia. El claim, la recepción y los barridos son transacciones en Postgres con `WHERE` de estado esperado; dos instancias compiten igual que dos hilos. El barrido de expiración es un `UPDATE ... WHERE status='RINGING' AND ring_expires_at <= @now`: puede correr en todas las instancias sin líder.
- **Bus SSE:** el `SseHub` está en memoria, así que un agente conectado a la instancia B no se entera de una oferta creada en A. Opciones: `LISTEN/NOTIFY` de Postgres (sin piezas nuevas; payload de hasta 8 KB, suficiente para ids) o Redis pub/sub. En los dos casos **solo como bus de fan-out**; la verdad sigue en Postgres y el cliente se resincroniza con el snapshot.
- **Pool de conexiones:** cada instancia abre hasta `Maximum Pool Size` conexiones. Con N instancias, `N x pool + margen para herramientas` debe caber en `max_connections` (hoy 1 x 100 + 50 = 150). A más instancias, poner PgBouncer en modo transacción delante de Postgres.
- **Barridos:** son seguros con varias instancias (CAS por fila, locks en el mismo orden), pero repiten trabajo. Para ahorrar carga se puede dejar uno solo con un advisory lock de Postgres (`pg_try_advisory_lock`).
- **Base de datos:** un solo nodo. Réplicas de lectura para el dashboard y las métricas si la consulta de métricas empieza a pesar.

## 11. Integración con un proveedor de telefonía real (propuesto)

El dominio y los casos de uso no conocen tipos del proveedor. Para conectar, por ejemplo, Twilio o Telnyx:

1. Un nuevo `IProviderEventMapper` (como `SimulatedEventMapper`): valida la firma del webhook, traduce `CallSid`/`CallStatus` a `call.incoming` / `call.hangup` / `call.completed` y usa el `CallSid` como `provider_call_id`.
2. Una nueva implementación de `ITelephonyProvider` (como `SimulatedProvider`) que hace `RingAgentAsync` (marcar al agente), `ConnectAsync` (puente entre prospecto y agente) y `HangupAsync` con la API REST del proveedor.
3. Registro por configuración: `Dispatch__Telephony__Provider=twilio`, añadiendo su rama en `TelephonyServiceCollectionExtensions` (hoy cualquier valor distinto de `simulated` falla al arrancar). La ruta ya es `POST /api/webhooks/telephony/{provider}`.
4. La idempotencia ya está resuelta por `UNIQUE(provider, provider_call_id)`: los reintentos del proveedor reciben 200 con `duplicate: true`.

Falta para producción: verificación de firmas, secretos fuera del repositorio y medir latencias de red reales.

## 12. Limitaciones conocidas

- **Cuelgue antes de que la recepción haga commit:** un `call.hangup` que llega mientras la transacción de `call.incoming` aún no confirma no encuentra la llamada (`NOT_FOUND` interno; el webhook responde 202 y lo ignora) y la llamada suena hasta el timeout de 30 s.
- **Aviso SSE perdido si el proceso cae entre el commit y la publicación.** No hay outbox. Los clientes se resincronizan con el snapshot REST al reconectar.
- **`claim.lost` se escribe fuera de la transacción del claim** (después del rollback del perdedor). Si esa escritura falla, la métrica `lostClaims` queda corta; el estado de la llamada no se ve afectado.
- **Suscriptor SSE descartado a los 256 mensajes en buffer.** Un cliente lento pierde el stream y debe reconectar y pedir snapshot (pasó 70-87 veces por corrida en la carga de saturación).
- Los ids SSE pueden llegar fuera de orden con publicaciones concurrentes (no hay `Last-Event-ID`; cada evento sobrescribe estado).
- En el panel de agente, un snapshot atrasado puede mostrar al agente `AVAILABLE` un instante; el siguiente evento lo corrige. Las ofertas ya cerradas no reaparecen.
- Sin autenticación: la identidad del agente viaja en la ruta o el cuerpo.
- Un solo nodo de base de datos y hub SSE en memoria (una sola instancia de API).
- **Oferta tardía perdida en una ventana corta:** si una llamada entra justo mientras un agente se libera (su recepción lo vio `BUSY` y confirma después), ese agente no la recibe; los agentes libres en ese momento sí.
- Sin cola de espera para llamadas sin agentes (diseño en la sección 14.1); sin tiempo de descanso (wrap-up) tras una llamada.
- Telefonía simulada: las latencias de red reales no están medidas.
- No probados automáticamente: el `: ping` SSE de 15 s y los bucles `PeriodicTimer` en sí (sus cuerpos sí: `SweeperService.TickAsync`, `MetricsTicker.TickAsync`).

## 13. Implementado / Parcial / Propuesto

| Área | Estado | Detalle |
|---|---|---|
| Agentes: crear, listar, estado, campañas, productos | Implementado | `POST/GET /api/agents`, `PATCH .../status`, heartbeat |
| Llamadas: webhook, id único, estados, eventos con hora | Implementado | `call_events` con hora de `IClock` en cada cambio |
| Ring-all, primer claim gana, resto cancelado | Implementado | Transacción de la sección 5 |
| Agente que se libera se suma a llamadas que siguen sonando | Implementado | Ofertas tardías: `docs/01-architecture.md` sección 5, `LateOfferTests` |
| Concurrencia: un ganador, perdedores `ALREADY_TAKEN` | Implementado | 200 iteraciones + órdenes forzados + índices únicos |
| Idempotencia de webhooks | Implementado | `UNIQUE(provider, provider_call_id)` |
| Timeout de timbre, cuelgue, completar, reaper, paso a OFFLINE | Implementado | Barrido cada 1 s |
| Los seis escenarios obligatorios automatizados | Implementado | Sección 7 |
| Marcas de latencia t0-t7 | Implementado | Sección 9 |
| Dashboard en vivo (SSE) con métricas obligatorias y propias | Implementado | p50/p95/p99, ofertas por llamada, claims perdidos, abandono, sin agente, `stale`, reintentos |
| Panel de agente (aceptar, rechazar, completar, estado) | Implementado | `/agent/:id` |
| Simulador: `demo-race`, `simulate`, `load`, `check-invariants`, caos | Implementado | Semilla impresa |
| Carga de 500 llamadas con números reales | Parcial | 3 corridas de saturación (500 / 50). Falta la variante 500 / 500 y la rampa |
| Retraso artificial para la demo del claim | Implementado | Solo fuera de `Production` |
| Adaptador de telefonía real (Twilio/Telnyx) | Propuesto | Sección 11 |
| Varias instancias (bus SSE, PgBouncer) | Propuesto | Sección 10 |
| Outbox para eventos SSE | Propuesto | Hoy: resincronización por snapshot |
| Autenticación de agentes y del webhook | Propuesto | |
| Cola de espera con contestadora, wrap-up | Propuesto | Sección 14.1 |
| Round Robin / batch / comparador de estrategias | No se hace | ADR-002 |

## 14. Camino a producción

1. Autenticación: agentes con token (JWT u OIDC) y firma del webhook del proveedor.
2. Adaptador del proveedor real y medición de latencias de red (sección 11).
3. Outbox transaccional para los avisos SSE.
4. Bus de fan-out (`LISTEN/NOTIFY` o Redis pub/sub) y varias instancias detrás de un balanceador, con PgBouncer (sección 10).
5. Cola de espera con contestadora (sección 14.1) y wrap-up configurable.
6. Observabilidad: exportar las métricas (`transactionRetries`, `lostClaims`, tramos t0-t7) a Prometheus/OpenTelemetry con alertas.
7. Completar la carga: variante 500 / 500, rampa hasta el punto de quiebre y corrida en un entorno separado de la máquina de desarrollo.

### 14.1 Cola de espera con contestadora (propuesta, no implementada)

Hoy, si no hay agente elegible, la llamada termina como `NO_AGENT_AVAILABLE`; si llegan más llamadas que agentes libres, las sobrantes suenan hasta 30 s: un agente que se libera en ese lapso se suma a su timbre (ofertas tardías, ya implementado), y si nadie la toma termina `UNANSWERED`. La propuesta: contestar al prospecto con un mensaje automático, decirle su posición en la fila, poner música en espera y ofrecer su llamada al primer agente que se libere.

- **Cuándo usarla:** solo si hay agentes elegibles conectados pero ocupados. Si no hay ninguno conectado (o es fuera de horario), ofrecer de inmediato devolución de llamada o buzón; decir "un agente lo atenderá" sería prometer algo falso.
- **Límites:** espera máxima configurable (a calibrar con datos), tamaño máximo de la cola por grupo de agentes y una salida en cualquier momento ("marque 1 y lo llamamos").
- **Concurrencia:** la cola decide *qué llamada* se ofrece; ring-all sigue decidiendo *qué agente* la gana, con el mismo claim atómico de la sección 5. Estados nuevos: `QUEUED` antes de `RINGING`, y `QUEUE_TIMEOUT` como final. Un despachador corre cuando entra una llamada, cuando un agente queda libre y en el barrido de cada segundo; toma la llamada más antigua de cada grupo bajo un advisory lock por grupo (`pg_advisory_xact_lock`), para que dos instancias no ofrezcan la misma. `FOR UPDATE SKIP LOCKED` solo no basta: saltaría la cabeza de la fila y rompería el orden. Si se liberan varios agentes a la vez, las siguientes llamadas se ofrecen a grupos de agentes distintos para no desperdiciar capacidad. Un cuelgue en espera es `ABANDONED`, con el mismo `WHERE` de estado esperado que hoy.
- **Posición y espera honestas:** posición = 1 + llamadas activas por delante en la misma cola (`order by enqueued_at, id`), y solo entre llamadas que atiende el mismo grupo de agentes; si no, el "tercero" puede pasar antes que el "primero". Espera estimada = llamadas por delante / ritmo reciente de asignaciones del grupo, anunciada como rango ("entre 1 y 3 minutos"). Sin datos suficientes, no se anuncia.
- **Costo:** el minuto en espera se paga al proveedor. Ejemplo con Twilio `<Enqueue>` y entrada local a US$0.0085/min (precio publicado, **a validar**): 1,000 llamadas × 2 min ≈ US$17. Se compara con el valor de un contacto en vivo recuperado.
- **Cumplimiento:** un mensaje automático dentro de una llamada que inició el prospecto no es la llamada saliente que regula la TCPA; la devolución de llamada sí es saliente y necesita consentimiento, horario y DNC (Reto 1, sección 8). Si se graba, el aviso depende del estado (algunos exigen consentimiento de todas las partes).
- **Métricas nuevas:** llamadas rescatadas por la cola, abandono según el tiempo de espera, espera p50/p95 y costo por contacto rescatado. Una llamada que contesta la contestadora no cuenta como asignada.
- **Por qué no está en el MVP:** exige control de audio del proveedor real, añade carreras nuevas (cuelgue en espera contra oferta), un despachador y reconciliación. No cabe en 7-9 h sin poner en riesgo el claim, que es el criterio principal. Además, su valor depende de que la falta de agentes sea por picos cortos y no por falta permanente de personal: con falta permanente la cola solo crece. Es un dato a pedir a Ecomfy.

## 15. Uso de IA

La dirección técnica, las decisiones de diseño y la aprobación de cada integración fueron humanas. La IA (Claude Code y Codex) se usó como herramienta de ingeniería para acelerar la ejecución:

- **Debate de diseño:** skills de consejo y revisión para contrastar alternativas antes de fijar cada decisión en [`docs/decisions/`](docs/decisions/).
- **Generación de código orquestada:** un orquestador reparte paquetes de trabajo a subagentes, cada uno en su propio worktree, sobre contratos congelados (`contracts-v1`) y con propiedad de archivos por paquete.
- **Revisión cruzada:** subagentes de revisión de código y de auditoría de concurrencia revisan cada rama antes de integrarla.
- **Verificación:** ningún cambio entra en `main` sin pasar la suite completa, incluida la prueba de carrera de 200 iteraciones; las cifras de carga salen de corridas reales.
