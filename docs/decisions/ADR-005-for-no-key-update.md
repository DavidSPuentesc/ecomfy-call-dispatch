# ADR-005 — Bloquear agentes y llamadas con `FOR NO KEY UPDATE`, no con `FOR UPDATE`

**Estado:** aceptada (WP2, 29-nov-2026). Reemplaza el `FOR UPDATE` del primer borrador de `docs/01-architecture.md` sección 4.

**Contexto.** Todas las transacciones de estado bloquean en el mismo orden: agente -> llamada -> ofertas por `id`. Las tablas `call_offers` y `call_events` tienen llave foránea hacia `agents` y `calls`. Cada `INSERT` en ellas hace que Postgres compruebe la llave foránea tomando un lock `KEY SHARE` sobre la fila referenciada.

`FOR UPDATE` choca con `KEY SHARE`. Con `FOR UPDATE` en el agente aparece un ciclo:

1. Un *reject* del agente A bloquea su oferta y luego inserta un evento: pide `KEY SHARE` sobre la fila del agente A.
2. Un *accept* del mismo agente A ya tiene el agente con `FOR UPDATE` y espera la oferta que tiene el reject.
3. Cada uno espera al otro: deadlock (`40P01`).

El barrido de expiración contra un reject o un accept de otra llamada tenía el mismo problema sobre la fila de `calls`.

**Decisión.** Agentes y llamadas se bloquean con `SELECT ... FOR NO KEY UPDATE`. Ese lock no choca con `KEY SHARE`, así que las comprobaciones de llave foránea no esperan. Sí choca con otro `FOR NO KEY UPDATE` (dos claims sobre el mismo agente o la misma llamada siguen serializados) y con el `FOR SHARE` de `ReceiveCall`, que es la serialización que necesitamos. Las ofertas se siguen bloqueando con `FOR UPDATE` en orden de `id`.

**Evidencia.** La auditoría de concurrencia (WP2, hallazgo F1) encontró que el barrido de expiración aún usaba `FOR UPDATE`. Con `FOR UPDATE` restaurado, `expiry_sweep_races_reject_without_deadlock` falla con `TransactionRetries` esperado 0, real 1 (un `40P01` real que solo salvaba el reintento). Con `FOR NO KEY UPDATE` pasa 50 de 50. Los tests `*_without_deadlock` exigen cero reintentos.

**Consecuencias.** (+) Sin deadlocks entre transacciones legítimas; el reintento por `40P01` queda como red de seguridad y se cuenta en la métrica `transactionRetries`. (-) Hay que saber explicar la diferencia entre los cuatro niveles de lock de fila de Postgres. Nadie puede cambiar la llave primaria de `agents` o `calls` mientras dura la transacción, cosa que el sistema nunca hace.

**Alternativas descartadas.** Quitar las llaves foráneas de `call_events` (se pierde integridad); escribir los eventos en otra transacción (se pierde la regla "estado y evento en la misma transacción"); depender del reintento (funciona, pero esconde un diseño con ciclos).
