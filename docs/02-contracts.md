# 02 — Contratos (API, webhook, SSE)

Congelado en WP0 con la etiqueta `contracts-v1`. Cambios solo por petición al orquestador. JSON en camelCase, instantes en ISO-8601 UTC. Sin autenticación en el MVP (limitación declarada).

## Errores

Cuerpo común: `{ "error": { "code": "ALREADY_TAKEN", "message": "..." } }`.

| HTTP | code | Cuándo |
|---|---|---|
| 400 | `VALIDATION_ERROR` | payload inválido |
| 404 | `NOT_FOUND` | agente, llamada o campaña inexistente |
| 409 | `ALREADY_TAKEN` | otro agente ganó la llamada |
| 409 | `CALL_EXPIRED` | el timbre ya venció o la llamada ya no está sonando |
| 409 | `OFFER_NOT_PENDING` | el agente no tiene oferta vigente para esa llamada |
| 409 | `AGENT_NOT_AVAILABLE` | el agente no está `AVAILABLE` (ocupado o desconectado) |
| 409 | `INVALID_TRANSITION` | transición de estado no permitida |
| 503 | `RETRY_EXHAUSTED` | la transacción abortó por deadlock/serialización (`40P01`/`40001`) 3 veces seguidas; el cliente puede reintentar |

## Campañas y agentes

- `POST /api/campaigns` `{ "id": "HEALTH_INSURANCE", "name": "Health insurance" }` -> 201
- `GET /api/campaigns` -> 200 `[ ... ]`
- `POST /api/agents` `{ "id": "AGT-001", "name": "Agent 01", "campaigns": ["HEALTH_INSURANCE"], "products": ["MEDICARE"], "profile": { } }` -> 201 (`id` opcional; el servidor genera uno si falta)
- `GET /api/agents` -> `[ { id, name, status, campaigns, products, currentCallId, lastSeenAt, offersReceived, callsAccepted } ]`
- `PATCH /api/agents/{id}/status` `{ "status": "AVAILABLE" | "BUSY" | "OFFLINE" }` -> 200 `{ agentId, status, currentCallId, expiredOfferCallIds, lateOffers }`. `BUSY` aquí es manual (sin llamada). `lateOffers` (`OfferNotice[]`) son las llamadas que siguen sonando y que se le acaban de ofrecer al pasar a `AVAILABLE`; también llegan por SSE como `offer.created`.
- `POST /api/agents/{id}/heartbeat` -> 204

## Entrada de llamadas (webhook simulado)

`POST /api/webhooks/telephony/{provider}` con `provider = simulated` en el MVP. Tipos de evento:

```json
{ "type": "call.incoming", "providerCallId": "SIM-000123", "from": "+13055550123",
  "campaignId": "HEALTH_INSURANCE", "product": "MEDICARE",
  "occurredAt": "2026-11-28T22:00:00Z", "providerConnectMs": 180 }
```
```json
{ "type": "call.hangup", "providerCallId": "SIM-000123", "occurredAt": "..." }
{ "type": "call.completed", "providerCallId": "SIM-000123", "occurredAt": "..." }
```

Respuestas: `call.incoming` -> 201 `{ "callId": "<uuid>", "status": "RINGING" | "NO_AGENT_AVAILABLE", "duplicate": false }`; evento repetido -> 200 con `duplicate: true` y el mismo `callId`. Eventos `hangup`/`completed` para llamada desconocida -> 202 (se registran y se ignoran).

## Ofertas y llamadas

- `POST /api/calls/{callId}/accept` `{ "agentId": "AGT-001" }` -> 200 `{ "callId": "...", "agentId": "...", "status": "ASSIGNED", "assignedAt": "..." }` o 409 (ver errores).
- `POST /api/calls/{callId}/reject` `{ "agentId": "AGT-001" }` -> 200
- `POST /api/calls/{callId}/ack` `{ "agentId": "AGT-001" }` -> 204 (marca `offer.delivered`, t4)
- `POST /api/calls/{callId}/complete` `{ "agentId": "AGT-001" }` -> 200 `{ callId, status, changed, agentId, cancelledOfferAgentIds, endedAt, lateOffers }`. `lateOffers`: llamadas que siguen sonando y que se le ofrecen al agente liberado.
- `GET /api/calls?status=&campaignId=&limit=100` -> `[ CallDto ]` ordenadas por entrada desc.
- `GET /api/calls/{callId}` -> `CallDto` + `offers[]`
- `GET /api/calls/{callId}/events` -> eventos con `type`, `agentId`, `at`, `payload`
- `GET /api/agents/{id}/snapshot` -> estado del agente + ofertas pendientes (para reconexión)
- `GET /api/metrics/snapshot` -> `MetricsDto`

`CallDto`: `{ id, providerCallId, from, campaignId, product, status, assignedAgentId, receivedAt, ringingAt, assignedAt, endedAt, endReason, assignmentMs, ringMs, providerConnectMs }`.

`MetricsDto`: `{ incoming, ringing, assigned, unanswered, noAgent, abandoned, agentsAvailable, agentsBusy, agentsOffline, avgAssignmentMs, p50AssignmentMs, p95AssignmentMs, p99AssignmentMs, offersPerCall, lostClaims, abandonmentRate, staleAgents, transactionRetries }` (`transactionRetries`: reintentos por `40P01`/`40001`; con el orden de locks debería ser 0).

## SSE

`GET /api/stream/dashboard` y `GET /api/stream/agents/{agentId}` devuelven `text/event-stream`. Cada mensaje: `event: <tipo>` + `data: <json>` + `id: <n>`. Al conectar, el servidor envía primero `snapshot`. Heartbeat de transporte cada 15 s como comentario (`: ping`).

| Evento | Stream | Datos |
|---|---|---|
| `snapshot` | ambos | estado completo (dashboard: métricas + llamadas recientes + agentes; agente: estado + ofertas) |
| `call.created` / `call.ringing` | dashboard | `CallDto` |
| `offer.created` | agente | `{ callId, campaignId, product, from, ringExpiresAt }` |
| `call.assigned` | ambos | `{ callId, agentId, assignedAt }` |
| `call.taken` | agente (perdedores) | `{ callId, winnerAgentId }` |
| `call.unanswered` / `call.abandoned` / `call.no_agent` / `call.completed` / `call.failed` | ambos | `{ callId, at }` |
| `offer.cancelled` / `offer.expired` | agente | `{ callId }` |
| `agent.status_changed` | dashboard | `{ agentId, status, currentCallId }` |
| `metrics.tick` | dashboard | `MetricsDto`, agrupado cada ~500 ms |

## Configuración (`appsettings` + variables de entorno, ver `.env.example`)

`ConnectionStrings__Postgres`, `Dispatch__RingTimeoutSeconds=30`, `Dispatch__HeartbeatTtlSeconds=15`, `Dispatch__AssignedGraceSeconds=60`, `Dispatch__SweepIntervalMs=1000`, `Dispatch__Telephony__Provider=simulated`, `Dispatch__Telephony__Simulated__ConnectMs=0` (tiempo de conexión simulado del proveedor).

## Tipos en código (WP0)

Los contratos de arriba viven como tipos C# en `src/Dispatch.Application` (`Commands.cs`, `Results.cs`, `Ports.cs`, `Result.cs`) y `src/Dispatch.Domain` (`Statuses.cs`, `DomainEvents.cs`). Los estados se escriben igual en la base, en C# y en JSON (`NO_AGENT_AVAILABLE`), así que no hay capa de traducción; la API serializa enums como texto. `GET /api/calls/{id}` devuelve `CallDto` con `offers`; en las listas `offers` es `null`.
