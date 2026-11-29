# ADR-001 — PostgreSQL como única fuente de verdad, sin Redis en el MVP

**Estado:** aceptada.

**Contexto.** El reto exige asignación única bajo concurrencia, persistencia, auditoría y métricas. Redis ofrece exclusión mutua rápida, pero crea un segundo sistema de verdad que puede divergir de la base de datos.

**Decisión.** El claim es una transacción en Postgres con `UPDATE` condicional (compare-and-swap) y rowcount verificado; los invariantes se refuerzan con índices únicos parciales. No hay Redis en el código.

**Consecuencias.** (+) Una sola fuente de verdad, auditoría y métricas desde `call_events`, menos piezas que defender. (-) Todo el tráfico de claims pasa por Postgres; el límite práctico será el pool de conexiones y la contención de filas de agentes (medido en la prueba de carga). **Cuándo se agregaría Redis:** fan-out de eventos entre varias instancias (pub/sub) o lock de coordinación a escala mayor, siempre como bus y nunca como fuente de verdad.

**Alternativas descartadas.** Redis con `SET NX` para el claim (riesgo de divergencia con la base, más estados de fallo); `SELECT FOR UPDATE SKIP LOCKED` en el flujo principal (útil para colas y round-robin, no para competir por una misma llamada).
