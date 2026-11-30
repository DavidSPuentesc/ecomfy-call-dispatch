# ADR-003 — .NET, SSE + POST, SQL explícito (Dapper)

**Estado:** aceptada (a petición de la persona dueña del proyecto: probar .NET).

**Contexto.** El cuello de botella del sistema son los viajes a Postgres y los locks de filas, no el lenguaje. .NET ofrece tipado fuerte, inyección de dependencias integrada, `Channel<T>` para fan-out sin bloqueos, buen rendimiento en I/O y Testcontainers para pruebas de integración reales.

**Decisión.** ASP.NET Core (minimal APIs), Npgsql + Dapper con SQL explícito, SSE para notificaciones y dashboard, `POST` para aceptar y rechazar, xUnit y Testcontainers.

**Razones.** SQL explícito hace visible y defendible el claim atómico (un ORM lo oculta). SSE es unidireccional y más simple que WebSockets para este caso; el agente acepta por `POST` idempotente.

**Por qué SSE y no WebSockets.** El servidor solo necesita empujar avisos (ofertas, "ya tomada", métricas); las acciones del agente (aceptar, rechazar, completar) son pocas y van mejor como `POST` con código HTTP claro (200 o 409 con `ALREADY_TAKEN`). SSE es HTTP normal: pasa por proxies, el navegador reconecta solo (`EventSource`) y se prueba con un `HttpClient`. WebSockets añadiría un protocolo bidireccional propio, manejo de mensajes de vuelta y un camino de error distinto del de la API REST, sin ganar nada en este caso.

**Cómo quedó implementado.** `SseHub` en memoria con un `Channel<T>` acotado a 256 mensajes por suscriptor (`SseHub.DefaultCapacity`). Si un cliente lento llena su buffer, el servidor corta su stream en vez de bloquear a los demás; el cliente reconecta y pide el snapshot REST (`GET /api/agents/{id}/snapshot`). En la carga de saturación esto pasó 70-87 veces por corrida, con 0 errores y 0 violaciones de invariantes en las tres corridas (`docs/load/2026-11-30/README.md`). Los avisos salen después del commit; si el proceso cae entre commit y publicación, el aviso se pierde y el cliente se resincroniza con el snapshot (no hay outbox).

**Riesgo asumido.** Si el equipo conoce menos .NET que otra pila, el riesgo está en la defensa. Mitigación: código pequeño y explicado, un ADR por decisión, ensayo de la defensa (`/defense`). Si el CPU del servidor llegara a ser el límite (no lo es hoy), la ruta caliente podría migrarse a Go o Rust; no se hace especulativamente.
