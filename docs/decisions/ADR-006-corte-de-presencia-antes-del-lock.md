# ADR-006 — El corte de presencia del accept se calcula antes del lock del agente (decisión R2)

**Estado:** aceptada (WP7, 30-nov-2026). Documentada en `docs/01-architecture.md` sección 5.

**Contexto.** La regla general es "leer `@now` de `IClock` después de tomar los locks", para que una transacción que esperó decida con la hora real. WP7 encontró que `AcceptOffer` calcula el corte de presencia (`last_seen_at > @now - 15 s`) **antes** de bloquear al agente; solo el `@now` del vencimiento del timbre se lee después. Lo mismo pasa con el rechazo, el cuelgue y la expiración, que leen `@now` antes de sus locks.

Efecto (lo muestra el orden 1 de `offline_sweep_races_accept_both_orders`): un accept que empezó con el agente vivo gana aunque el agente pase el TTL de presencia mientras ese accept espera el lock.

**Opciones.** (a) Mantenerlo y documentarlo. (b) Revalidar `last_seen_at` con un reloj leído después del lock.

**Decisión.** (a). Es seguro porque cada `UPDATE` lleva su `WHERE` de estado esperado: el accept que esperó gana solo si el agente sigue `AVAILABLE` sin llamada y la llamada sigue `RINGING` sin vencer, y el vencimiento sí se revalida con reloj fresco. El peor caso es un agente que murió mientras esperaba el lock y gana la llamada. Ese caso ya tiene camino definido: "desconexión después de aceptar" (la llamada queda `ASSIGNED`, el agente se marca `stale` y el reaper la cierra como `FAILED` a los 60 s). El clic llegó a tiempo; eso basta como prueba de vida.

**Revisión.** El `concurrency-auditor` (revisión de WP7) aceptó la opción (a): los pasos del claim siguen protegidos y el peor caso es el camino documentado.

**Consecuencias.** (+) Menos código y ninguna lectura extra del reloj en la ruta caliente. (-) La regla "`@now` después de los locks" tiene una excepción escrita que hay que saber defender. Mejora pendiente propuesta por el orquestador: contar el accept como heartbeat (decisión de la dueña, no implementada).
