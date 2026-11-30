Status: BLOCKED_ENV

## Trabajo realizado

Implementadas las funciones puras de transición de llamadas, ofertas y agentes, con rechazos esperados como `Transition.Rejected("INVALID_TRANSITION")`. Añadidas elegibilidad por estado, ausencia de asignación, campaña y producto; cálculo de plazo y expiración inclusiva para llamadas sonando. Se conservan las firmas de WP0, sus estados y el registro inmutable `DomainEvent` con constantes centralizadas en `EventTypes`, que ya estaban implementados.

Pruebas escritas antes de modificar las reglas: siete transiciones válidas de llamada y todas las combinaciones inválidas; estados terminales; matriz completa de ofertas y agentes; retorno a disponible tras liberar la asignación; filtros de elegibilidad y frontera temporal exacta. No incorporan I/O, reloj real ni esperas.

## Archivos modificados

- `src/Dispatch.Domain/StateMachines.cs`
- `src/Dispatch.Domain/Rules.cs`
- `tests/Dispatch.Domain.Tests/DomainRulesTests.cs`
- `docs/reports/WP1-report.md`

## Cómo ejecutarlo

Desde la raíz: `bash scripts/verify.sh --unit`. Tras resolver el entorno, ejecutar `bash scripts/verify.sh --unit --repeat 50` para comprobar repetibilidad.

## Verificación y comprobaciones pendientes

- `dotnet test tests/Dispatch.Domain.Tests --no-restore --nologo`: salida 1 antes de ejecutar pruebas. Error exacto: `CSC : error CS2012: No se puede abrir "C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP1\src\Dispatch.Domain\obj\Debug\net10.0\Dispatch.Domain.dll" para escribir -- Access to the path 'C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP1\src\Dispatch.Domain\obj\Debug\net10.0\Dispatch.Domain.dll' is denied.` No se pudo observar el fallo funcional de los stubs en la fase roja.
- `bash scripts/verify.sh --unit`: salida 1 durante build, 37 errores, 0 advertencias. Entre ellos: `error MSB3191: No se puede crear el directorio "bin\Debug\net10.0\". Access to the path 'C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP1\src\Dispatch.Application\bin\Debug\net10.0\' is denied.` También `MSB4018`, `System.UnauthorizedAccessException` al generar archivos en `obj`, y el `CS2012` anterior.
- No se repitieron los comandos bloqueados ni se cambiaron permisos, proyectos o rutas de salida para eludir restricciones. La verificación solicitada había sido iniciada antes de implementar las reglas; el bloqueo impide validar tanto compilación como resultados finales.
- `git diff --check`: correcto. Revisión estática de las reglas y de la ausencia de dependencias nuevas.
- Se intentaron `git add` con los cuatro archivos explícitos y `git commit -m "feat(domain): implement lifecycle and eligibility rules"`; ambos quedaron bloqueados por `fatal: Unable to create 'C:/Cursos-proyectos/ecomfy-propuesta/ecomfy-call-dispatch/.git/worktrees/WP1/index.lock': Permission denied`. No hay commit nuevo; los cambios permanecen en el worktree sin preparar. No se reintentó ni se alteraron permisos.
- Pendientes: compilación final, ejecución de pruebas unitarias y 50 repeticiones; integración con Docker y verificación completa reservadas al orquestador.

## Supuestos y límites conocidos

- Los identificadores se comparan con semántica ordinal, sensible a mayúsculas, sin normalización.
- `IsExpired` identifica timbres vencidos únicamente en `RINGING`; un plazo ausente no expira.
- No se añade validación de configuración de timeout al dominio: el helper suma el intervalo suministrado.
- `AgentStateMachine` protege cambios manuales: sin llamada permite cualquier estado válido, incluidos cambios idempotentes; con llamada solo permite permanecer `BUSY` desde `BUSY`. La transacción de completar/reaper libera `current_call_id` antes de evaluar el estado final con `holdsCall: false`. La prueba de completar comprueba las reglas, no ejecuta una transacción ni demuestra liberación persistida.
- Heartbeat, exclusión concurrente, publicación y persistencia de eventos corresponden a otros paquetes. WP1 no garantiza unicidad en memoria.

## Requests

- Orquestador: ejecutar la verificación en un entorno con acceso de escritura de .NET a `bin`/`obj`; no se requiere modificar archivos compartidos para las reglas implementadas.
- Aclaración para WP2/WP3: la arquitectura no enumera una tabla de transiciones de agente ni define semántica de cambios idempotentes. Confirmar la interpretación de `holdsCall` descrita arriba al integrar; si se necesita validar una liberación del sistema mientras aún conserva la asignación, la firma congelada no distingue esa operación de un cambio manual. No se detectaron contradicciones entre contratos y tabla de llamadas.

## AI usage notes

Codex generó las pruebas y las implementaciones a partir de los contratos congelados. Conservó los tipos y eventos existentes sin regenerarlos ni añadir dependencias. La lectura del código inicial precisó la regla de elegibilidad para incluir `CurrentCallId is null`, además del resumen del paquete. No se hicieron correcciones derivadas de ejecución funcional porque el compilador quedó bloqueado por permisos; la revisión final fue estática y no sustituye pruebas verdes.
