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

Orden de locks fijo: **agente -> llamada -> oferta**. Todos los instantes (`@now`) vienen de `IClock`.

```sql
-- 1) reclamar al agente (invariante: una llamada activa por agente)
UPDATE agents
   SET status = 'BUSY', current_call_id = @callId
 WHERE id = @agentId AND status = 'AVAILABLE';            -- 0 filas => 409 AGENT_NOT_AVAILABLE

-- 2) reclamar la llamada (invariante: un ganador por llamada)
UPDATE calls
   SET status = 'ASSIGNED', assigned_agent_id = @agentId, assigned_at = @now
 WHERE id = @callId AND status = 'RINGING'
   AND assigned_agent_id IS NULL AND ring_expires_at > @now; -- 0 filas => 409 ALREADY_TAKEN / CALL_EXPIRED

-- 3) la oferta del agente debe existir y estar vigente
UPDATE call_offers SET status = 'ACCEPTED', responded_at = @now
 WHERE call_id = @callId AND agent_id = @agentId AND status = 'PENDING'; -- 0 filas => 409 OFFER_NOT_PENDING

-- 4) cancelar el resto
UPDATE call_offers SET status = 'CANCELLED', responded_at = @now
 WHERE call_id = @callId AND status = 'PENDING';
UPDATE call_offers SET status = 'CANCELLED', responded_at = @now
 WHERE agent_id = @agentId AND status = 'PENDING' AND call_id <> @callId;

-- 5) eventos (call.assigned, offer.cancelled x N) en call_events; COMMIT
```

Cualquier `UPDATE` con 0 filas provoca `ROLLBACK` y respuesta 409 con código específico. Las notificaciones SSE se emiten **después del commit**; si el proceso cae justo ahí, el cliente recupera su estado con el snapshot REST al reconectar.

Defensa en profundidad (índices e invariantes en `001_init.sql`): `ux_calls_one_active_per_agent`, `ux_agents_current_call`, `ck_agent_call_implies_busy`, `ux_calls_provider_event`.

## 5. Otras operaciones atómicas

- **ReceiveCall:** `INSERT ... ON CONFLICT (provider, provider_call_id) DO NOTHING RETURNING id`. Si no devuelve fila, es duplicado: responde 200 con la llamada existente (`duplicate: true`) sin crear ofertas. Luego busca agentes elegibles (`AVAILABLE` + campaña + producto); si hay, pone la llamada en `RINGING` con `ring_expires_at` y crea las ofertas en lote; si no, `NO_AGENT_AVAILABLE`.
- **Rechazo:** `UPDATE call_offers SET status='REJECTED' WHERE ... AND status='PENDING'`. Si todas las ofertas quedan rechazadas o vencidas, la llamada pasa a `UNANSWERED` al vencer el timbre (no antes; el timbre es único para todos).
- **Hangup del prospecto:** `UPDATE calls SET status='ABANDONED' WHERE status='RINGING'`; si ya estaba `ASSIGNED`, pasa a `COMPLETED` con `end_reason='caller_hangup'` y libera al agente. La carrera hangup vs. accept la resuelve el compare-and-swap sobre `status`.
- **Expiración (barrido cada segundo):** `UPDATE calls SET status='UNANSWERED' WHERE status='RINGING' AND ring_expires_at <= @now RETURNING id`, luego ofertas a `EXPIRED`. Es atómico y sirve con varias instancias sin líder.
- **Completar:** `calls ASSIGNED -> COMPLETED`; `agents BUSY -> AVAILABLE`, `current_call_id = NULL`.
- **Heartbeat y reaper:** `POST /agents/{id}/heartbeat` actualiza `last_seen_at`. Agentes `AVAILABLE` sin heartbeat en 15 s pasan a `OFFLINE` y sus ofertas pendientes a `EXPIRED`. Agente `BUSY` con llamada asignada que no reconecta en el periodo de gracia (60 s): llamada `FAILED`, agente `OFFLINE`.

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

Métricas propias justificadas: p50/p95/p99 de asignación (la media oculta colas), ofertas por llamada (costo de ring-all), claims perdidos (contención), tasa de abandono (calidad de servicio), llamadas sin agente (capacidad), tasa de rechazo/expiración (calidad de agentes), agentes `stale` (salud de conexión).

## 8. Integración futura con un proveedor real

1. Nuevo `IProviderEventMapper` (ej. `TwilioEventMapper`): valida firma del webhook, traduce `CallSid`/`CallStatus` a `call.incoming` / `call.hangup` / `call.completed` y usa `CallSid` como `provider_call_id`.
2. Nueva implementación de `ITelephonyProvider` que hace `RingAgentAsync` (dial al agente), `ConnectAsync` (puente) y `HangupAsync` con el SDK/REST del proveedor.
3. Registro por configuración (`Dispatch:Telephony:Provider`). El dominio y los casos de uso no cambian.
4. Idempotencia ya resuelta por `UNIQUE(provider, provider_call_id)`; los reintentos del proveedor responden 200.

## 9. Limitaciones conocidas (para el README)

Sin autenticación (la identidad del agente viaja en la ruta); un solo nodo de base de datos; hub SSE en memoria; sin cola de espera para llamadas sin agentes; sin tiempo de descanso (wrap-up) tras llamada; telefonía simulada, así que latencias de red reales no están medidas.
