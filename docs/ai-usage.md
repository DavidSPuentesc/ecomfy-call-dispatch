# Uso de IA

El enunciado pide declarar qué herramientas de IA se usaron y para qué, y que la persona pueda explicar y defender todo el código. Este documento sale de `docs/reports/` (un informe por paquete y sus revisiones), de `docs/STATUS.md` y del historial de commits. No está escrito de memoria.

## Herramientas

| Herramienta | Rol real | Para qué se usó |
|---|---|---|
| Claude Code (orquestador) | Planificación, base, persistencia, revisión, integración | WP0 (solución, esquema, puertos, contratos congelados), WP2 (transacción de claim y repositorios Postgres), verificación y commit de los borradores de Codex, integración de cada paquete y las correcciones posteriores en `main` |
| Claude Code (workers en worktrees) | Implementación | WP4 (API, SSE, adaptador de telefonía), WP6 (dashboard), WP7 (escenarios y carreras), rondas de corrección de WP3 y WP5, WP8 (Reto 1, con búsqueda web), WP9 (esta documentación) |
| Subagentes `code-reviewer` y `concurrency-auditor` | Revisión de solo lectura | Revisión de cada paquete antes de integrarlo y auditoría adversarial del claim (WP2, WP7) |
| Codex CLI 0.166.0 | Implementador (solo primeros borradores) | Primer borrador de WP1 (dominio), WP3 (casos de uso) y WP5 (simulador) |
| Mesa de consejeros de IA (varios modelos) | Discusión previa | Opciones iniciales de arquitectura y el esqueleto del Reto 1; las decisiones finales quedaron en los ADRs |

Los agentes comerciales de la simulación **no** usan IA: son bots deterministas con semilla (ADR-004).

## Qué pasó con Codex (y por qué el plan cambió)

El plan original era que Codex implementara los paquetes acotados (WP1, WP3, WP4, WP5, WP6) y que Claude revisara, para que cada paquete lo revisara "el otro modelo".

- **Gate 0 (29-nov-2026):** la prueba de humo de Codex pasó (codex-cli 0.166.0, Windows 11).
- **En los worktrees reales falló.** El sandbox de Windows no dejaba escribir `bin/` ni `obj/` (`error CS2012 ... Access to the path ... Dispatch.Domain.dll is denied`, `MSB3191`) ni el `index.lock` de `.git/worktrees/<WP>/` (`fatal: Unable to create '.../.git/worktrees/WP1/index.lock': Permission denied`). Codex escribió código pero no pudo compilarlo, probarlo ni hacer commit (`docs/reports/WP1-report.md`).
- **Decisión:** los borradores de WP1, WP3 y WP5 que Codex ya había generado los verificó y commiteó el orquestador (commits `27c4ca6`, `db3fe7d`, `67a747a`). Los paquetes restantes de Codex (WP4, WP6) y las rondas de corrección pasaron a workers de Claude.
- **Consecuencia para la revisión cruzada:** la revisión dejó de ser "entre modelos distintos" y pasó a los subagentes `code-reviewer` y `concurrency-auditor`, que son Claude revisando código de Claude (salvo WP1, WP3 y WP5, donde revisaron código de Codex). Es una limitación declarada: el revisor no es independiente del autor como se había planeado. Lo compensan las pruebas contra Postgres real y las carreras forzadas en ambos órdenes.

## Qué detectaron las revisiones y las pruebas (y se corrigió)

Ejemplos concretos, con el informe donde está la evidencia.

1. **Deadlock por llaves foráneas con `FOR UPDATE`** (WP2, `docs/reports/WP2-report.md`). La arquitectura inicial bloqueaba al agente con `FOR UPDATE`. Insertar en `call_events`/`call_offers` toma `KEY SHARE` sobre el agente, que choca con `FOR UPDATE`: un reject y un accept del mismo agente se bloqueaban en círculo. Se cambió a `FOR NO KEY UPDATE`. La auditoría de concurrencia encontró después que el barrido de expiración seguía con `FOR UPDATE` sobre `calls` (hallazgo F1); la prueba `expiry_sweep_races_reject_without_deadlock` lo demostró con un `40P01` real antes del arreglo y pasó 50 de 50 después. Ver ADR-005.
2. **Paso 6 del accept sin `WHERE` de estado esperado** (WP2, auditoría F2). Ahora exige `status='AVAILABLE' AND current_call_id IS NULL` y comprueba una fila.
3. **Sweeper que moría en silencio** (WP3, `WP3-review-claude.md`). El borrador de Codex tenía un bucle que terminaba con la primera excepción del repositorio y además saltaba ticks. Se dejó `TickAsync` sin estado y el temporizador en el host.
4. **Ofertas no publicadas si fallaba una lectura posterior al commit** (WP3). La llamada quedaba `RINGING` sin que ningún agente recibiera la oferta. Ahora `offer.created` se publica primero.
5. **Filtro de cancelación del sweeper** (WP4, `WP4-review-claude.md`). `catch ... when (ex is not OperationCanceledException)` dejaba que un timeout interno terminara el bucle y detuviera el host. Se cambió a `when (!stoppingToken.IsCancellationRequested)`.
6. **Snapshot atrasado que "reabría" ofertas** (WP6, `WP6-review-claude.md`). En el panel de agente, un snapshot pedido antes de `call.taken` y recibido después volvía a mostrar como sonando una llamada ya tomada. Se agregó una lista de llamadas cerradas; la prueba se escribió primero y se vio fallar.
7. **Simulador que medía al bot y no al servidor** (WP5, `WP5-review-claude.md`). El borrador de Codex reportaba `assignedAt - receivedAt`, que incluye el tiempo de reacción simulado. Se agregaron los tramos de servidor `dispatch` y `claim` leídos de `call_events`. Además, sus pruebas vivían en la app de consola y `dotnet test` no las ejecutaba.
8. **t6 `claim.committed` nunca se escribía** (WP7, petición R1). La constante existía pero ningún código la usaba; WP7 dejó una prueba que fallaba. El orquestador lo corrigió en `10f8654` y la prueba se activó.
9. **Invariante de timestamps demasiado estricto** (revisión de WP7 por `concurrency-auditor`). Exigía que los eventos de una llamada tuvieran hora creciente según su `id`, pero dos transacciones solapadas pueden escribir legítimamente una hora menor con un `id` mayor. Habría dado falsas violaciones en `check-invariants` durante la carga. Se quitó (`10f8654`) y se agregaron dos invariantes útiles: `BUSY` si y solo si retiene una llamada, y ninguna oferta `PENDING` para un agente no disponible.
10. **El simulador no completaba la carga de 500 llamadas** (`6470a31`). 500 webhooks simultáneos agotaban los puertos efímeros de Windows (se limitó el número de conexiones del cliente), un 409 en el `ack` contaba como error cuando es una pérdida normal, la limpieza en `finally` ocultaba la excepción real, y el pool de 100 de la API dejaba sin conexiones a `check-invariants` (se subió `max_connections` a 150 en `docker-compose.yml`).
11. **Reto 1** (`docs/reports/WP8-report.md`). La verificación con fuentes corrigió errores del esqueleto generado por la mesa de consejeros: la fecha de la regla "revoke all" de la FCC, los precios de excedente y el plan anual de First Orion, y una fuente que ya no cargaba. Lo que no se pudo confirmar quedó marcado "a validar".

Otras correcciones menores están en la sección "AI usage notes" de cada informe (por ejemplo: registros de Dapper que no se materializaban, una prueba que olvidaba que avanzar 30 s también vence el heartbeat, una carrera latente en una prueba SSE).

## Qué no se delegó

- **Stack:** .NET lo eligió la dueña del proyecto (ADR-003).
- **Alcance:** solo ring-all, sin Redis, telefonía simulada; qué se implementa y qué queda propuesto (ADR-001, ADR-002, tabla del README).
- **Criterio de integración:** ningún paquete se integró sin `scripts/verify.sh` completo con Docker en su rama y en el merge de prueba con `main` (`scripts/integrate.sh`).
- **Reglas de repositorio:** sin atribución de IA en los commits; este documento es el lugar donde se declara.
- **La defensa técnica.**

## Qué se escribió a mano

Según los informes de los paquetes, **todo el código y las pruebas fueron generados por IA** (Codex o Claude) y revisados por los subagentes antes de integrarse. Ningún informe registra código escrito a mano. El trabajo humano registrado es de decisión: el stack, el alcance y las reglas del repositorio, más la preparación de la defensa. Si la dueña modifica código a mano antes de la entrega, debe agregarlo aquí.

## Cómo se controló la calidad del código generado

- Contrato primero (`docs/02-contracts.md`, etiqueta `contracts-v1`) antes de escribir código de paquetes.
- Un worktree y una rama por paquete, con rutas propias; nadie edita archivos de otro paquete.
- Pruebas contra Postgres real (Testcontainers), sin `Sleep`: barreras para el solapamiento y transacciones retenidas con `pg_blocking_pids` para forzar cada orden de una carrera.
- Carrera de 200 iteraciones y repetición de 50 corridas para los escenarios.
- Prueba de mutación del claim ejecutada antes de prometerla en la defensa (`docs/reports/WP2-report.md`).
- Números de carga solo de corridas reales guardadas en `docs/load/2026-11-30/`.
