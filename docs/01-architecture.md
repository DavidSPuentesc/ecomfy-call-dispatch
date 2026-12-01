# 01 — Arquitectura

Contrato congelado en WP0 (solo el orquestador lo modifica). Si algo aquí es incorrecto, se corrige por petición, no por edición directa de un worker.

## 1. Estilo

Monolito modular en cuatro capas. Las dependencias apuntan hacia adentro.

```
Dispatch.Api            (interfaces: HTTP, webhooks, SSE)      -> Application
Dispatch.Application    (casos de uso + puertos)               -> Domain
Dispatch.Domain         (estados, transiciones, reglas puras)  -> nada
Dispatch.Infrastructure (Postgres, reloj, SSE hub, proveedor)  -> implementa puertos de Application
```

Justificación: separa la lógica de negocio del proveedor telefónico (se puede cambiar de Twilio a Telnyx escribiendo un adaptador y un mapper), hace las pruebas deterministas (reloj inyectable) y mantiene la garantía de unicidad en la base de datos, no en el dominio.

SOLID aplicado donde reduce riesgo: DIP (puertos), SRP (un caso de uso por archivo), OCP solo en los puertos. Sin Strategy de distribución: ver ADR-002.

## 2. Puertos (Application)

| Puerto | Responsabilidad | Implementación |
|---|---|---|
| `IClock` | `UtcNow` y `Monotonic()` | `SystemClock`; `FakeClock` en tests |
| `ICallRepository` | Operaciones atómicas sobre llamadas y ofertas | `Infrastructure/Postgres` (Dapper, SQL explícito) |
| `IAgentRepository` | Agentes, estado, elegibilidad | `Infrastructure/Postgres` |
| `IEventPublisher` | Publica eventos de dominio a suscriptores SSE | `Infrastructure/Realtime` |
| `ITelephonyProvider` | `HangupAsync`, `RingAgentAsync`, `ConnectAsync` (hoy simulado) | `Infrastructure/Telephony/SimulatedProvider` |
| `IProviderEventMapper` | Traduce payload del proveedor a evento de dominio | uno por proveedor (`simulated`, futuros `twilio`, `telnyx`) |

El repositorio **no oculta la transacción**: `AcceptOffer` es un método explícito que ejecuta toda la transacción de la sección 4.

## 3. Estados

**Llamada:** `RECEIVED -> RINGING -> ASSIGNED -> COMPLETED`; terminales alternativos `UNANSWERED` (timeout de timbre), `NO_AGENT_AVAILABLE`, `ABANDONED` (colgó sonando), `FAILED` (agente asignado perdido más allá del periodo de gracia).

**Agente:** `OFFLINE`, `AVAILABLE`, `BUSY` (por llamada o manual). `BUSY` con `current_call_id` solo lo pone el sistema.

**Oferta:** `PENDING -> ACCEPTED | REJECTED | EXPIRED | CANCELLED`.

Transiciones válidas viven en `Dispatch.Domain` como funciones puras, y cada `UPDATE` en SQL lleva el estado esperado en el `WHERE` (compare-and-swap).

| De | A | Disparador |
|---|---|---|
| RECEIVED | RINGING | hay agentes elegibles; se crean ofertas |
| RECEIVED | NO_AGENT_AVAILABLE | no hay agentes elegibles |
| RINGING | ASSIGNED | un agente acepta y gana el claim |
| RINGING | UNANSWERED | vence `ring_expires_at` |
| RINGING | ABANDONED | `call.hangup` del proveedor |
| ASSIGNED | COMPLETED | `complete` o `call.completed` o cuelgue del prospecto |
| ASSIGNED | FAILED | reaper tras perder al agente más allá de gracia |

## 4. Transacción de aceptación (el corazón del sistema)

Una sola transacción `READ COMMITTED`. Orden de locks fijo: **agente -> llamada -> ofertas (por `id` ascendente)**. Ese orden vale para **todas** las transacciones del sistema (sección 5), no solo para el accept. Única extensión: al terminar una llamada asignada, el agente liberado bloquea después las llamadas que siguen sonando (`FOR SHARE`, por `id`) para las ofertas tardías; es seguro porque la llamada que termina nunca está `RINGING`, así que nadie que bloquee llamadas que suenan espera por ella.

**`FOR NO KEY UPDATE`, no `FOR UPDATE`, en agentes y llamadas.** Insertar en `call_events` o `call_offers` dispara la comprobación de llave foránea, que toma `KEY SHARE` sobre la fila del agente y de la llamada. `FOR UPDATE` choca con `KEY SHARE` (un reject y un accept del mismo agente, o el barrido y un reject, se bloquean en círculo: deadlock); `FOR NO KEY UPDATE` no choca con `KEY SHARE` pero sí con otro claim y con el `FOR SHARE` de `ReceiveCall`, que es la serialización que necesitamos. Lo prueban los tests `*_without_deadlock`, que exigen cero reintentos.

```sql
-- 1) bloquear al agente y validar que puede tomar llamadas
SELECT id FROM agents
 WHERE id = @agentId AND status = 'AVAILABLE' AND current_call_id IS NULL
   AND last_seen_at > @heartbeatCutoff
   FOR NO KEY UPDATE;                                     -- 0 filas => 409 AGENT_NOT_AVAILABLE

-- @now se lee de IClock AQUÍ, después de obtener el lock: si el accept esperó,
-- la comprobación de vencimiento usa la hora real de decisión, no la de llegada.

-- 2) reclamar la llamada: compare-and-swap (invariante: un ganador por llamada)
UPDATE calls
   SET status = 'ASSIGNED', assigned_agent_id = @agentId, assigned_at = @now
 WHERE id = @callId AND status = 'RINGING'
   AND assigned_agent_id IS NULL AND ring_expires_at > @now; -- 0 filas => ver "código del 409"

-- 3) bloquear en orden todas las ofertas que se van a tocar (evita deadlock entre accepts cruzados)
SELECT id FROM call_offers
 WHERE (call_id = @callId OR agent_id = @agentId) AND status = 'PENDING'
 ORDER BY id FOR UPDATE;

-- 4) la oferta del agente debe existir y estar vigente
UPDATE call_offers SET status = 'ACCEPTED', responded_at = @now
 WHERE call_id = @callId AND agent_id = @agentId AND status = 'PENDING'; -- 0 filas => 409 OFFER_NOT_PENDING

-- 5) cancelar el resto (puede afectar 0 filas legítimamente)
UPDATE call_offers SET status = 'CANCELLED', responded_at = @now
 WHERE (call_id = @callId OR agent_id = @agentId) AND status = 'PENDING';

-- 6) ocupar al agente (fila ya bloqueada en 1); se hace al final para que un perdedor
--    nunca choque con ux_agents_current_call y reciba un 23505 en vez de un 409
UPDATE agents SET status = 'BUSY', current_call_id = @callId WHERE id = @agentId;

-- 7) eventos (call.assigned, offer.cancelled x N) en call_events; COMMIT
```

**Código del 409.** Si el paso 1, 2 o 4 devuelve 0 filas: `ROLLBACK` y 409. Para el paso 2 se lee el estado de la llamada dentro de la misma transacción y se elige el código: `ASSIGNED` => `ALREADY_TAKEN`; `RINGING` vencida, `UNANSWERED` o `ABANDONED` => `CALL_EXPIRED`. Los pasos 3 y 5 pueden afectar 0 filas sin error.

**Por qué el perdedor recibe `ALREADY_TAKEN`.** Tres accepts simultáneos sobre la misma llamada: el ganador bloquea la fila de `calls` en el paso 2; los otros esperan ese lock; al hacer commit, Postgres re-evalúa el `WHERE` sobre la versión nueva (`status = 'ASSIGNED'`) y devuelve 0 filas. No hay lectura previa en la aplicación: la decisión es del `UPDATE`.

**Deadlock y serialización.** Si Postgres aborta con `40P01` (deadlock) o `40001`, se reintenta la **transacción completa** hasta 3 veces; si persiste, 503. Nunca se convierte en un 409 de negocio. Con el orden de locks anterior no debería ocurrir; el reintento es la red de seguridad y se cuenta como métrica.

Las notificaciones SSE se emiten **después del commit**; si el proceso cae justo ahí, el cliente recupera su estado con el snapshot REST al reconectar. Cada evento SSE lleva el `status` de la llamada para que una oferta retrasada no "reabra" en el cliente una llamada ya terminada.

Defensa en profundidad (índices e invariantes en `001_init.sql`): `ux_calls_one_active_per_agent`, `ux_agents_current_call`, `ux_call_offers_one_accepted`, `fk_agents_current_call`, `ck_agent_call_implies_busy`, `ux_calls_provider_event`. Lo que la base **no** garantiza por sí sola (y depende del orden de las transacciones): que `calls.assigned_agent_id` y `agents.current_call_id` apunten uno al otro, y que los estados terminales no se reabran. Ambas cosas las revisa `check-invariants`.

## 5. Otras operaciones atómicas

Reglas comunes: **una transacción por operación** (llamada + agente + ofertas + eventos juntos); mismo orden de locks que el accept (agente -> llamada -> ofertas por `id`); `@now` se lee de `IClock` después de obtener los locks; todo escritor de varias ofertas las bloquea antes con `SELECT ... ORDER BY id FOR UPDATE` (un `UPDATE` masivo no garantiza orden); reintento completo ante `40P01`.

Excepción aceptada a "`@now` después de los locks" (decisión R2, WP7): el corte de presencia del accept (`last_seen_at > @now - 15 s`) se calcula **antes** del lock del agente, y el rechazo, el cuelgue y la expiración leen `@now` antes de sus locks. Es seguro porque cada `UPDATE` lleva su `WHERE` de estado esperado: un accept que esperó el lock gana solo si el agente sigue `AVAILABLE` y la llamada sigue `RINGING` sin vencer (esto sí se revalida con reloj fresco). El peor caso es un agente que murió mientras esperaba el lock y gana: es el mismo camino documentado de "desconexión después de aceptar" (reaper a los 60 s). El clic llegó a tiempo; eso basta como prueba de vida.

- **ReceiveCall:** `INSERT ... ON CONFLICT (provider, provider_call_id) DO NOTHING RETURNING id`. Si no devuelve fila, es duplicado: responde 200 con la llamada existente (`duplicate: true`) sin crear ofertas. Después, en la misma transacción, selecciona los candidatos con `FOR SHARE OF agents ORDER BY agents.id` (elegible = `AVAILABLE` + `current_call_id IS NULL` + `last_seen_at > @heartbeatCutoff` + campaña + producto). El lock compartido deja que varias llamadas entrantes lean los mismos agentes a la vez, pero hace esperar a un accept o a un paso a `OFFLINE` hasta que las ofertas estén creadas: así nunca nace una oferta para un agente que ya se ocupó o se desconectó. Si hay candidatos, `RINGING` con `ring_expires_at` y ofertas en lote; si no, `NO_AGENT_AVAILABLE`.
- **Rechazo:** `UPDATE call_offers SET status='REJECTED' WHERE ... AND status='PENDING'`. Si todas las ofertas quedan rechazadas o vencidas, la llamada pasa a `UNANSWERED` al vencer el timbre (no antes; el timbre es único para todos).
- **Hangup del prospecto:** primero el CAS `UPDATE calls SET status='ABANDONED' WHERE id=@callId AND status='RINGING'` y cancelación de ofertas. Si devuelve 0 filas porque la llamada ya está `ASSIGNED`, se hace `ROLLBACK` y se ejecuta la rama "llamada asignada" (abajo) en una transacción nueva; nunca se pide el lock del agente teniendo ya el de la llamada. La carrera hangup vs. accept la resuelve el lock de la fila de `calls`: quien llega primero decide.
- **Expiración (barrido cada segundo):** `UPDATE calls SET status='UNANSWERED' WHERE status='RINGING' AND ring_expires_at <= @now RETURNING id`, luego bloqueo ordenado y ofertas a `EXPIRED`. Solo toca llamadas y ofertas, nunca agentes. Exactamente en `ring_expires_at` gana la expiración (`>` en el accept, `<=` aquí). Es atómico y sirve con varias instancias sin líder. En las pruebas el barrido se invoca a mano tras avanzar el `FakeClock`.
- **Llamada asignada que termina (completar, cuelgue tras asignar, reaper):** 1) leer `assigned_agent_id` sin lock; 2) `SELECT ... FROM agents WHERE id=@agentId FOR NO KEY UPDATE`; 3) CAS sobre la llamada con `WHERE id=@callId AND status='ASSIGNED' AND assigned_agent_id=@agentId`; 4) liberar al agente **solo si sigue siendo el dueño**: `UPDATE agents SET status=@next, current_call_id=NULL WHERE id=@agentId AND status='BUSY' AND current_call_id=@callId`. Si la llamada ya era terminal, responde idempotente (200, sin tocar al agente). Esto evita que un `complete` repetido de una llamada vieja libere al agente en mitad de otra.
  - Completar o cuelgue: llamada `COMPLETED` (`end_reason` = `agent_complete` / `caller_hangup` / `provider_completed`), agente `AVAILABLE`.
  - Reaper: llamada `FAILED`, agente `OFFLINE`, revalidando `last_seen_at` **después** del lock (si llegó un heartbeat entretanto, no hace nada).
- **Agente que vuelve a quedar libre (ofertas tardías):** cuando un agente pasa a `AVAILABLE` (al completar o colgarse su llamada, o con `PATCH .../status`), en la misma transacción y con su lock ya tomado se suma al ring-all de las llamadas elegibles que **siguen sonando**: `SELECT ... FROM calls WHERE status='RINGING' AND ring_expires_at > @now` (más campaña, producto, presencia y sin oferta previa para ese agente) `ORDER BY id FOR SHARE`, e inserta una oferta `PENDING` por llamada. La llamada conserva su `ring_expires_at`: sumarse tarde no alarga el timbre. `FOR SHARE` choca con el `FOR NO KEY UPDATE` del accept, el cuelgue y la expiración: si alguno tomó la llamada antes, el `WHERE` se revalida y la llamada se omite; si llega después, espera a que la oferta exista y la cierra con las demás. Un agente que ya rechazó esa llamada no la recibe de nuevo; si su oferta se canceló porque ganó otra llamada, o venció porque se desconectó, sí (una fila nueva: la unicidad es `ux_call_offers_one_pending`, una oferta `PENDING` por llamada y agente). Límite conocido: una llamada cuya recepción leyó al agente como `BUSY` y confirma después de esta consulta no se le ofrece (igual que antes de esta mejora).
- **Heartbeat:** `UPDATE agents SET last_seen_at = GREATEST(COALESCE(last_seen_at, @now), @now) WHERE id=@agentId` (un heartbeat retrasado no retrocede el reloj). Solo actualiza presencia: no cambia `status`. Volver de `OFFLINE` a `AVAILABLE` exige `PATCH /api/agents/{id}/status` explícito (que también fija `last_seen_at = @now`, para que el agente sea elegible de inmediato), y un heartbeat nunca resucita una llamada `FAILED`.
- **Paso a OFFLINE (barrido):** agentes `AVAILABLE` con `last_seen_at <= @now - 15 s` pasan a `OFFLINE` y sus ofertas pendientes a `EXPIRED`, con el mismo orden de locks y revalidando el vencimiento bajo lock. El periodo de gracia de un agente `BUSY` (60 s) se cuenta desde `last_seen_at`.

## 6. Tiempo real

- Dos streams SSE: `/api/stream/dashboard` y `/api/stream/agents/{agentId}`. Cada suscriptor tiene un `Channel<T>` acotado; si se llena, se descarta el suscriptor (el cliente reconecta y pide snapshot).
- El dashboard recibe actualizaciones agrupadas cada ~500 ms (coalescing) para no saturarse con 500 llamadas.
- Escalar a varias instancias: el hub en memoria deja de bastar. Opciones documentadas: `LISTEN/NOTIFY` de Postgres o Redis pub/sub **solo como bus de fan-out**, nunca como fuente de verdad.

## 7. Métricas y marcas de tiempo (escenario 4)

Puntos de medición por llamada (todos en `call_events`, reloj de pared del servidor; las diferencias se calculan con reloj monotónico):

| Marca | Evento | Dónde se toma |
|---|---|---|
| t0 | `call.received` | entrada del webhook |
| t1 | `call.persisted` | tras insertar |
| t2 | `offers.created` | tras crear ofertas |
| t3 | `offer.sent` (por agente) | al escribir en el stream SSE |
| t4 | `offer.delivered` (opcional) | ack del cliente (`POST /calls/{id}/ack`) |
| t5 | `accept.received` | entrada del accept |
| t6 | `claim.committed` | tras commit del claim |
| t7 | `assigned.emitted` | al emitir `call.assigned` |

Métricas obligatorias: llamadas entrantes, en distribución, asignadas, sin respuesta, agentes disponibles y ocupados, tiempo promedio de asignación; por llamada: id, campaña, producto, hora, estado, ganador, tiempo hasta asignación, tiempo que timbró, tiempo de conexión del proveedor (simulado); por agente: id, estado, campañas, llamadas recibidas, aceptadas.

Métricas propias justificadas: p50/p95/p99 de asignación (la media oculta colas), ofertas por llamada (costo de ring-all; incluye las ofertas tardías a agentes que se liberan mientras la llamada suena), claims perdidos (contención), tasa de abandono (calidad de servicio), llamadas sin agente (capacidad), tasa de rechazo/expiración (calidad de agentes), agentes `stale` (salud de conexión).

## 8. Integración futura con un proveedor real

1. Nuevo `IProviderEventMapper` (ej. `TwilioEventMapper`): valida firma del webhook, traduce `CallSid`/`CallStatus` a `call.incoming` / `call.hangup` / `call.completed` y usa `CallSid` como `provider_call_id`.
2. Nueva implementación de `ITelephonyProvider` que hace `RingAgentAsync` (dial al agente), `ConnectAsync` (puente) y `HangupAsync` con el SDK/REST del proveedor.
3. Registro por configuración (`Dispatch:Telephony:Provider`). El dominio y los casos de uso no cambian.
4. Idempotencia ya resuelta por `UNIQUE(provider, provider_call_id)`; los reintentos del proveedor responden 200.

## 9. Limitaciones conocidas (para el README)

Sin autenticación (la identidad del agente viaja en la ruta); un solo nodo de base de datos; hub SSE en memoria; sin cola de espera para llamadas sin agentes; sin tiempo de descanso (wrap-up) tras llamada; telefonía simulada, así que latencias de red reales no están medidas.
