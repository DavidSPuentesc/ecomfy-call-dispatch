# ADR-001 — PostgreSQL como única fuente de verdad, sin Redis en el MVP

**Estado:** aceptada.

**Contexto.** El reto exige asignación única bajo concurrencia, persistencia, auditoría y métricas. Redis ofrece exclusión mutua rápida, pero crea un segundo sistema de verdad que puede divergir de la base de datos.

**Decisión.** El claim es una transacción en Postgres con `UPDATE` condicional (compare-and-swap) y rowcount verificado; los invariantes se refuerzan con índices únicos parciales. No hay Redis en el código.

**Consecuencias.** (+) Una sola fuente de verdad, auditoría y métricas desde `call_events`, menos piezas que defender. (-) Todo el tráfico de claims pasa por Postgres; el límite práctico será el pool de conexiones y la contención de filas de agentes (medido en la prueba de carga). **Cuándo se agregaría Redis:** fan-out de eventos entre varias instancias (pub/sub) o lock de coordinación a escala mayor, siempre como bus y nunca como fuente de verdad.

**Lo que mostró la implementación (30-nov-2026).**
- Los locks de fila se toman con `FOR NO KEY UPDATE` en agentes y llamadas, no con `FOR UPDATE` (ver ADR-005).
- El pool de la API es de 100 conexiones (`Maximum Pool Size=100`). Con el `max_connections=100` por defecto de Postgres, la API puede ocupar todas y `check-invariants` o `psql` no entran; por eso `docker-compose.yml` sube `max_connections` a 150.
- En la carga de saturación (`docs/load/2026-11-30/README.md`) el claim p99 varía entre 353 y 888 ms; hipótesis no medida: compite por ese pool con la ráfaga de ~25 000 ofertas. Es el límite práctico anunciado arriba, medido en una sola máquina.

**Alternativas descartadas.** Redis con `SET NX` para el claim (riesgo de divergencia con la base, más estados de fallo); `SELECT FOR UPDATE SKIP LOCKED` en el flujo principal (útil para colas y round-robin, no para competir por una misma llamada).
