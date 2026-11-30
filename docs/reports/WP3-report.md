Status: BLOCKED_ENV

## Trabajo realizado

Se añadieron los doce casos de uso de WP3, uno por archivo: recepción, aceptación, rechazo, cuelgue, finalización (por agente y por proveedor), expiración, reaper, estado manual, registro, campañas, heartbeat y ack. Validan entradas, delegan las transacciones a los puertos existentes y conservan los errores tipados del repositorio. Los eventos se publican después del retorno exitoso; los duplicados y las finalizaciones sin cambios no vuelven a publicar.

`SweeperService` ofrece `TickAsync` para invocación determinista y `RunAsync` para un host, sin dependencia de ASP.NET. El intervalo se controla con `IClock.Monotonic()` y las opciones existentes. Los repositorios conservan la responsabilidad de leer el reloj después de tomar locks; Application solo toma las mediciones de entrada de receive y accept.

Se añadieron pruebas de los cinco criterios explícitos de aceptación, elegibilidad, liberación del agente, registro/rechazo/ack, finalización por proveedor, presencia, reaper e intervalo. Una barrera explícita detiene la recepción antes del commit simulado para comprobar que todavía no se publicaron eventos. No se usan Sleep ni Delay en las pruebas.

## Archivos tocados

Solo archivos nuevos propios de WP3:

- `src/Dispatch.Application/ReceiveCall.cs`, `AcceptOffer.cs`, `RejectOffer.cs`, `AckOffer.cs`, `HangupCall.cs`, `CompleteCall.cs`.
- `src/Dispatch.Application/ExpireRinging.cs`, `ReapStaleAgents.cs`, `SetAgentStatus.cs`, `RegisterAgent.cs`, `CreateCampaign.cs`, `RecordHeartbeat.cs`.
- `src/Dispatch.Application/SweeperService.cs`, `UseCaseEvents.cs`.
- `tests/Dispatch.Application.Tests/UseCaseTests.cs`, `LifecycleTests.cs`.
- `tests/Dispatch.Application.Tests/Support/InMemoryRepositories.cs`, `RecordingEventPublisher.cs`.
- `docs/reports/WP3-report.md`.

El `FakeClock` existente se reutilizó sin modificar. No se editaron contratos, proyectos, paquetes ni archivos de otros propietarios.

## Cómo ejecutarlo

Desde el worktree: `bash scripts/verify.sh --unit`. Tras resolver el entorno, comprobar determinismo con `bash scripts/verify.sh --unit --repeat 50`. WP4 puede registrar las clases por constructor; `ExecuteAsync` implementa los tipos de `IUseCase` existentes. El host debe ejecutar una sola instancia del bucle del sweeper o invocar sus ticks secuencialmente.

## Verificación y comprobaciones no ejecutadas

Se ejecutó `bash scripts/verify.sh --unit`. Terminó con código 1 en build, antes de ejecutar pruebas. Errores exactos:

```text
CSC : error CS2012: No se puede abrir "C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP3\src\Dispatch.Domain\obj\Debug\net10.0\Dispatch.Domain.dll" para escribir -- Access to the path 'C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP3\src\Dispatch.Domain\obj\Debug\net10.0\Dispatch.Domain.dll' is denied. [C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP3\src\Dispatch.Domain\Dispatch.Domain.csproj]
CSC : error CS2012: No se puede abrir "C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP3\tools\Dispatch.Simulator\obj\Debug\net10.0\Dispatch.Simulator.dll" para escribir -- Access to the path 'C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP3\tools\Dispatch.Simulator\obj\Debug\net10.0\Dispatch.Simulator.dll' is denied. [C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP3\tools\Dispatch.Simulator\Dispatch.Simulator.csproj]
```

Resultado: 0 advertencias, 2 errores, tiempo 00:00:50.43. No se reintentó, no se cambiaron permisos y no se redirigieron artefactos para eludir la restricción. Las pruebas añadidas y el código final no tienen compilación ni ejecución confirmadas. No se ejecutaron las 50 repeticiones, integración con PostgreSQL/Docker ni suite completa. El orquestador debe ejecutar la verificación completa de rama y merge de prueba.

## Supuestos

- El retorno exitoso de cada operación mutadora significa que su transacción ya hizo commit; WP3 no reimplementa reglas de concurrencia ni reintentos SQL.
- Los timestamps de los resultados se preservan cuando están disponibles. Para notificaciones sin timestamp en el resultado se usa el reloj inyectado tras el commit.
- Crear campañas, registrar heartbeat y ack no tienen un evento SSE nuevo especificado; no se inventó ninguno. El registro de mediciones persistentes del ack pertenece a su transacción del repositorio.
- La identificación opcional del agente se delega a `RegisterAgentAsync`, tal como permite el comando existente.

## Límites conocidos

- Sin outbox, una excepción del publicador o caída después del commit puede perder notificaciones. La recuperación sigue siendo por snapshot, como establece la arquitectura.
- Receive necesita `GetCallAsync` después del commit para los payloads `CallDto` de `call.created`/`call.ringing`; el resultado congelado de receive no contiene ese DTO. Una lectura fallida puede impedir la publicación y una carrera puede devolver el estado posterior de la llamada.
- El fake de repositorios es para secuencias unitarias y usa los valores por defecto de 30/15/60 segundos. No reproduce locks PostgreSQL ni sirve como prueba de seguridad concurrente. Su modelo de métricas no está implementado y la lectura de auditoría devuelve una lista vacía; esas funciones no participan en estas pruebas. Los errores SQL, retries e invariantes mediante SQL corresponden a WP2/WP7.
- Los errores de proveedor desconocido se conservan; su traducción a HTTP 202 y registro del webhook ignorado corresponden a WP4 y al adaptador/repositorio.

## Requests

- Desbloquear la escritura de los artefactos de compilación de Domain y Simulator en el entorno del orquestador y ejecutar `bash scripts/verify.sh --unit --repeat 50`, además de la verificación completa. No se solicita modificar permisos desde este worker.
- Resolver la discrepancia entre arquitectura §6 (cada evento SSE lleva status para impedir reaperturas tardías) y los payloads congelados de `docs/02-contracts.md`/`OfferNotice` (offer.created sin status). Se respetó el contrato de mayor precedencia, sin ampliar tipos compartidos. Afecta WP3/WP4/WP6.
- Considerar incluir el `CallDto` confirmado y timestamps de commit en `ReceiveCallResult` para evitar la lectura adicional y permitir payloads y marcas temporales precisos; afecta WP2/WP3/WP4. La implementación actual utiliza los puertos sin cambiarlos.

## AI usage notes

Codex generó los casos de uso, el helper de publicación, el sweeper, los fakes, las pruebas y este informe. La revisión estática corrigió la ruta de finalización por proveedor, el destinatario de la asignación, la validación de profile y las reglas de presencia/reaper del fake. Las primeras pruebas de validación se escribieron antes de producción y se lanzó la verificación; el bloqueo impidió observar un fallo funcional y luego un verde. El resto de pruebas y soporte se completó sin ejecución, por lo que no se declara un ciclo TDD verificado ni criterios de aceptación aprobados. Todo el código requiere compilación, ejecución y revisión del orquestador.

## Bloqueo de Git al entregar

Después de inspeccionar `git status --short`, se intentó `git add --` con la lista explícita de los 19 archivos propios. Git rechazó la operación:

```text
fatal: Unable to create 'C:/Cursos-proyectos/ecomfy-propuesta/ecomfy-call-dispatch/.git/worktrees/WP3/index.lock': Permission denied
```

No se reintentó ni se cambiaron permisos. No fue posible preparar ni crear el commit solicitado; los cambios quedan sin seguimiento en el worktree. Los comandos posteriores `git diff --cached --check` y `git diff --cached --stat` no mostraron contenido porque el staging falló; no validan estos archivos nuevos. No se hizo merge, rebase, push ni se iniciaron otros agentes. El orquestador debe preparar y revisar estos archivos, ejecutar las verificaciones y crear el commit, por ejemplo `feat(application): add dispatch use cases and lifecycle tests`.
