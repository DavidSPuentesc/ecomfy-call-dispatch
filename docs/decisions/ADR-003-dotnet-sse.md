# ADR-003 — .NET, SSE + POST, SQL explícito (Dapper)

**Estado:** aceptada (a petición de la persona dueña del proyecto: probar .NET).

**Contexto.** El cuello de botella del sistema son los viajes a Postgres y los locks de filas, no el lenguaje. .NET ofrece tipado fuerte, inyección de dependencias integrada, `Channel<T>` para fan-out sin bloqueos, buen rendimiento en I/O y Testcontainers para pruebas de integración reales.

**Decisión.** ASP.NET Core (minimal APIs), Npgsql + Dapper con SQL explícito, SSE para notificaciones y dashboard, `POST` para aceptar y rechazar, xUnit y Testcontainers.

**Razones.** SQL explícito hace visible y defendible el claim atómico (un ORM lo oculta). SSE es unidireccional y más simple que WebSockets para este caso; el agente acepta por `POST` idempotente.

**Riesgo asumido.** Si el equipo conoce menos .NET que otra pila, el riesgo está en la defensa. Mitigación: código pequeño y explicado, un ADR por decisión, ensayo de la defensa (`/defense`). Si el CPU del servidor llegara a ser el límite (no lo es hoy), la ruta caliente podría migrarse a Go o Rust; no se hace especulativamente.
