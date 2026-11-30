# 03 — Plan de pruebas

Pirámide: ~60 % unitarias (reloj y RNG falsos), ~30 % integración con Postgres real (Testcontainers), ~10 % E2E y carga. **Un solo comando:** `dotnet test` (el contenedor de Postgres lo levanta Testcontainers). Regla: cada prueba pasa 50 corridas seguidas; nada de `Sleep`/`Delay`.

## Herramientas de determinismo

- `FakeClock` (avanza a mano) para timeout de timbre, expiración y heartbeat.
- Barrera de sincronización: N tareas esperan en `Barrier`/`TaskCompletionSource` y se liberan juntas para forzar solapamiento. Un `Task.WhenAll` simple no garantiza solapamiento. Cada contendiente usa **su propia conexión y transacción**; el estado inicial se prepara y se confirma antes de liberar la barrera; cada iteración usa datos nuevos (ids distintos).
- Carreras con orden forzado (sin `Sleep`): el test abre la transacción A, la detiene en un punto (`TaskCompletionSource`) con el lock tomado, lanza B y comprueba que B está esperando consultando `pg_blocking_pids(<pid de B>)` desde una tercera conexión; luego libera A. Así se prueban **los dos órdenes** de cada carrera. Los timeouts solo sirven para fallar rápido si algo se cuelga, nunca para provocar el resultado.
- Los barridos (expiración, OFFLINE, reaper) se invocan a mano en el test tras avanzar el `FakeClock`; no hay hilos en segundo plano dentro de las pruebas.
- Las 200 iteraciones de la carrera dan evidencia estadística; la prueba de orden forzado es la que demuestra cada intercalado.
- Simulador con `Random` sembrado (`--seed`), que imprime la semilla usada.
- Verificación final por SQL (`InvariantChecker`): cero llamadas con más de un ganador, cero agentes con más de una llamada `ASSIGNED`, cero ofertas `ACCEPTED` por llamada distintas de 1, timestamps de eventos monótonos por llamada, cada llamada `ASSIGNED` apunta a un agente cuyo `current_call_id` es esa llamada (y al revés), ninguna llamada terminal sigue retenida por un agente, ninguna oferta `PENDING` en una llamada que ya no está `RINGING`.

## Pruebas por nombre

**Dominio / aplicación (unitarias)**
- `call_state_machine_rejects_invalid_transitions`
- `ring_timeout_marks_unanswered_after_30s_fake_clock`
- `caller_hangup_while_ringing_cancels_all_offers`
- `ring_all_selects_only_eligible_by_campaign_product_and_status`
- `agent_returns_available_when_call_completes`
- `simulator_same_seed_same_decisions`

**Integración (Postgres real)**
- Escenario 1: `three_agents_accept_simultaneously_exactly_one_wins` (barrera, 3 a 10 agentes, **200 iteraciones**), `losers_receive_ALREADY_TAKEN`, `no_duplicate_assignment_after_race`.
- Un agente, una llamada: `agent_cannot_win_two_calls_concurrently`.
- Escenario 5: `duplicate_webhook_sequential_creates_one_call`, `duplicate_webhook_concurrent_x10_creates_one_call`.
- Escenario 3: `agent_disconnect_before_accept_offer_expires_and_others_can_win`, `disconnect_after_accept_keeps_assignment_and_marks_agent_stale`.
- Escenario 6: `no_eligible_agents_ends_as_NO_AGENT_AVAILABLE_with_event`.
- Ciclo de vida: `late_accept_after_expiry_is_rejected`, `late_accept_after_cancel_is_rejected`, `hangup_races_accept_exactly_one_outcome` (ambos órdenes), `event_log_timestamps_monotonic_per_call`.
- Carreras de locks (orden forzado): `accept_waiting_on_lock_rechecks_expiry_with_fresh_clock` (el reloj avanza mientras el accept espera; debe dar `CALL_EXPIRED`), `crossed_accepts_on_two_calls_finish_without_deadlock` (A acepta X y B acepta Y con ofertas cruzadas), `stale_complete_does_not_free_agent_on_new_call` (completar C1 dos veces tras asignar C2), `receive_call_never_offers_to_agent_that_went_busy_or_offline`, `heartbeat_vs_reaper_both_orders`.
- Esquema: `db_rejects_second_assigned_call_for_same_agent` (índice parcial), `db_rejects_second_winner_for_same_call`.

**E2E**
- `sse_three_agent_clients_accept_one_gets_assigned_two_get_taken` (clientes SSE reales contra `WebApplicationFactory`).

## Escenario 2: carga (500 llamadas y más)

```
dotnet run -c Release --project tools/Dispatch.Simulator -- load --calls 500 --agents 50 --seed 42 [--warmup 50] [--ramp 500,1000,2000,5000]
```

Reporta: p50/p95/p99 de asignación, throughput (llamadas/s), notificaciones por llamada, errores, asignaciones duplicadas (esperado 0, verificado con SQL), tamaño de pool, hardware (CPU/RAM). Se ejecuta 3 veces y se muestra la dispersión. Variantes obligatorias: 500 llamadas / 500 agentes (base) y 500 llamadas / 50 agentes (saturación: solo 50 pueden asignarse, el resto debe terminar de forma definida). La rampa busca el punto de quiebre (probablemente el pool de conexiones o la contención de filas de agentes) y se reporta honestamente. Los números van al README con la advertencia: telefonía simulada, máquina local.

## Demo de la defensa

- `demo-race`: botón y comando que lanzan 3 agentes manuales con barrera y muestran 1 ganador y 2 `ALREADY_TAKEN`, junto al log de eventos con marcas de tiempo.
- Interruptor de retraso artificial (solo demo) entre lectura y claim, para mostrar que el claim atómico lo resiste.
- Prueba de mutación en vivo (defensa en profundidad): quitar `AND status = 'RINGING' AND assigned_agent_id IS NULL` del paso 2 del accept y correr `scripts/verify.sh --race`. Resultado esperado y **comprobado en WP2 antes de prometerlo**: sigue habiendo un solo ganador (la oferta ya cancelada y `ux_agents_current_call` lo frenan), pero `losers_receive_ALREADY_TAKEN` falla porque el perdedor ahora recibe `OFFER_NOT_PENDING`. Mensaje para el evaluador: el compare-and-swap es la primera línea; la base tiene dos más. Si se quiere mostrar un doble ganador real, hay que quitar además el índice y el `status = 'PENDING'` de la oferta, y eso se explica, no se demuestra en vivo.
