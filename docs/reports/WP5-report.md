Status: BLOCKED_ENV

## Trabajo realizado

Se implementaron `simulate`, `load`, `demo-race` y `check-invariants`, además de `self-test` para verificar decisiones sin dependencias adicionales. Solo se modificaron rutas de WP5 y este informe.

- Bots registrados con identificadores nuevos por ejecución y una campaña sintética aislada: heartbeat cada 5 s, SSE con comentarios y mensajes multilínea, recuperación por snapshot REST y reconexión. Perfiles `fast`, `slow`, `selective`, `unstable`, `manual`; configuración mediante `--profiles` (lista circular).
- Decisiones con RNG sembrado; la semilla se imprime. El hash estable de agente/llamada evita depender del orden de ejecución de tareas. Los tiempos de espera del simulador usan `Task.Delay`; las pruebas no usan esperas temporales.
- Caos: duplicación de webhooks con comprobación de identidad/idempotencia, desconexión y demora adicional antes de responder a la oferta. `--notify-jitter-ms` simula retraso en el cliente; no altera el servidor.
- Carga: envío concurrente de llamadas, warmup descartado, rampa de tamaños de lote, espera de estados definidos, p50/p95/p99 por marcas `assignedAt - receivedAt` del servidor, throughput con `Stopwatch`, ofertas por llamada, errores, estados finales, CPU lógico, memoria disponible para .NET y observación sobre pool del servidor. Salida tabular y JSON; percentiles sin asignaciones son `null`.
- En carga los ganadores conservan la llamada hasta finalizar cada lote: con 50 agentes no se reutilizan plazas durante la medición. Después se completan las llamadas asignadas. En `simulate` se completan inmediatamente para permitir tráfico continuo.
- `demo-race` espera snapshot SSE y una oferta por agente antes de liberar una barrera `TaskCompletionSource`; exige un HTTP 200 y el resto HTTP 409 `ALREADY_TAKEN`, e imprime eventos del servidor.
- Checker SQL de solo lectura en snapshot repetible: ganadores múltiples, agentes con varias llamadas, oferta aceptada incoherente, referencias agente/llamada en ambos sentidos, ofertas pendientes fuera de timbre, eventos no monótonos y reapertura posterior a eventos terminales. Cero infracciones devuelve 0; infracciones o errores devuelven 1.

## Archivos modificados

Todos bajo `tools/Dispatch.Simulator/`: `Program.cs`, `Options.cs`, `Decisions.cs`, `Api.cs`, `Bot.cs`, `Runner.cs`, `Invariants.cs`, `SimulatorTests.cs`. También `docs/reports/WP5-report.md`. Sin cambios en proyectos, paquetes, contratos ni scripts compartidos.

## How to run

Desde la raíz, con API y PostgreSQL previamente disponibles:

```bash
# Prueba local de decisiones, sin servidor ni base de datos.
dotnet run --project tools/Dispatch.Simulator -- self-test

# Demo con barrera y eventos.
dotnet run --project tools/Dispatch.Simulator -- demo-race --agents 3 --base-url http://localhost:5000

# Tráfico continuo con mezcla de perfiles.
dotnet run --project tools/Dispatch.Simulator -- simulate --agents 20 --rate 5/s --duration 60 --seed 42 --profiles fast,slow,selective,unstable,manual

# Base y saturación; ejecutar cada variante tres veces y comparar JSON.
# ConnectionStrings__Postgres permite incluir SQL en el informe de carga.
export ConnectionStrings__Postgres='Host=localhost;Port=5432;Database=dispatch;Username=dispatch;Password=dispatch'
dotnet run -c Release --project tools/Dispatch.Simulator -- load --calls 500 --agents 500 --seed 42 --warmup 50 --json base.json
dotnet run -c Release --project tools/Dispatch.Simulator -- load --calls 500 --agents 50 --seed 42 --warmup 50 --json saturation.json

# La rampa sustituye --calls: cada número representa un lote concurrente completo.
dotnet run -c Release --project tools/Dispatch.Simulator -- load --agents 50 --seed 42 --ramp 500,1000,2000,5000 --json ramp.json

# Caos opcional.
dotnet run --project tools/Dispatch.Simulator -- load --calls 500 --agents 50 --seed 42 --dup-webhook-rate 0.1 --disconnect-rate 0.05 --notify-jitter-ms 200

dotnet run --project tools/Dispatch.Simulator -- check-invariants
bash scripts/verify.sh --unit
```

Usar las credenciales reales del entorno local en la variable, sin guardarlas en Git. En PowerShell, configurar `$env:ConnectionStrings__Postgres` en vez de `export`. Puede indicarse `--base-url` en cualquier comando HTTP. `--settle-timeout 90` limita la espera por llamadas que sigan sonando; aumentarlo si el servidor tiene un timbre mayor.

## Comprobaciones y evidencia

- Prueba escrita antes de `Decisions.cs`: build inicialmente falló con CS0246 por el tipo aún inexistente. Esto verifica ausencia de implementación, pero no constituye un ciclo rojo de aserción en xUnit.
- `dotnet run --project tools/Dispatch.Simulator --no-restore -- self-test`: código 0; `simulator_same_seed_same_decisions: PASS (50 runs)`. Incluye los cinco perfiles, 100 decisiones por perfil y repetición, igualdad de resultados, límites del perfil rápido y omisión del manual. Compiló el simulador completo con warnings como errores.
- `bash scripts/verify.sh --unit`: código 1 durante build, 38 errores. Primer error exacto: `error MSB3191: No se puede crear el directorio "bin\Debug\net10.0\". Access to the path 'C:\Cursos-proyectos\ecomfy-propuesta\ecomfy-wt\WP5\tests\Dispatch.Application.Tests\bin\Debug\net10.0\' is denied.` También MSB4018 (`System.UnauthorizedAccessException`) y MSB3101/MSB3491 en artefactos de compilación. No se reintentó ni se redirigieron artefactos para eludir la restricción.
- No llegaron a ejecutarse las suites Domain/Application del script. No se ejecutaron integración/Testcontainers, corrupción controlada de datos ni tráfico real de 500 llamadas. El `Program.cs` de la API en este punto inicial solo mapea `/health`; los endpoints dependen de WP4. No se inventan números de carga ni se declara aceptación E2E cumplida.

## Supuestos y límites conocidos

- La API debe implementar exactamente contratos v1, en particular snapshot con `pendingOffers` y detalle de llamada con `offers`.
- Se crean campaña y agentes por ejecución; no se eliminan porque no existe contrato de borrado. Los bots se ponen OFFLINE al finalizar normalmente; una interrupción o fallo durante setup/cleanup puede dejar recursos que expiran por TTL. Usar una base de demostración dedicada.
- Mismas entradas y semilla dan mismas decisiones; identificadores UUID, tiempos de red, orden del servidor y ganador real no se prometen repetibles entre ejecuciones de carga. Las identidades nuevas forman parte de la entrada de decisión.
- Sin conexión SQL el reporte declara `sqlChecked=false` y `invariantViolations=null`; nunca afirma cero duplicados sin comprobarlos. La consulta SQL examina toda la base, no solo esta ejecución.
- Throughput comprende envío, espera y lectura de detalles hasta estado definido; no es throughput aislado del webhook. Los percentiles incluyen solo llamadas asignadas. La memoria reportada es el límite disponible para .NET, no un inventario físico de RAM. La configuración real del pool pertenece al despliegue.
- `simulate` acepta inmediatamente la finalización después de ganar; su duración gobierna el envío, y luego espera asentamiento. `manual` no responde automáticamente.
- Falta validación automatizada HTTP/SSE y de SQL con PostgreSQL real. Las pruebas incluidas no están descubiertas por `dotnet test`: ver petición siguiente.

## Requests

1. Añadir un proyecto xUnit de simulador bajo esta carpeta (o autorizar su integración en un proyecto existente), referencias/paquetes ya aprobados en bootstrap y registro en solución/`scripts/verify.sh --unit`. Los `.csproj`, la solución y el script son exclusivos del orquestador; WP5 no puede incorporar por sí solo la prueba obligatoria `simulator_same_seed_same_decisions` a `dotnet test`. Por ahora existe el ejecutable `self-test`, sin añadir dependencias.
2. Ejecutar verificación completa e integración con WP4/WP2, demo-race, checker antes/después de corrupción controlada y las dos variantes de 500 llamadas tres veces; trasladar JSON con números reales al README (WP9). El bloqueo de permisos impidió la verificación global en este entorno.
3. Conflicto documental: arquitectura §6 afirma que cada evento SSE lleva `status`, pero contratos v1 define varios payloads sin ese campo (por ejemplo `offer.created`, `call.assigned`). Se dio precedencia al contrato: el simulador no exige el campo adicional y confirma estados por REST/resultado del accept. Aclarar la arquitectura o versionar el contrato mediante el orquestador.

## AI usage notes

Codex generó el cliente HTTP/SSE, bots, decisiones, carga, demo, SQL, comprobaciones y este informe leyendo los contratos y esquema existentes. Se mantuvieron DTO locales en JSON para no crear referencias a capas del backend. Se corrigió el diseño de decisiones para usar hash estable por identidad en vez de compartir RNG entre tareas concurrentes, y se separó completar inmediatamente en simulación de conservar BUSY en saturación. La primera prueba detectó ausencia de `Decisions`; la implementación posterior compiló y pasó su autocomprobación. La prueba no sustituyó xUnit ni una validación real de concurrencia: esas limitaciones quedan declaradas para revisión del orquestador.

## Bloqueo de commit

Se intentó preparar los ocho archivos del simulador y crear dos commits pequeños, pero Git rechazó la escritura del índice. Error exacto: `fatal: Unable to create 'C:/Cursos-proyectos/ecomfy-propuesta/ecomfy-call-dispatch/.git/worktrees/WP5/index.lock': Permission denied`. Los intentos de commit incluidos en la misma invocación fallaron por el mismo motivo; no se reintentó después ni se alteraron permisos. No hay commits nuevos; los cambios quedan locales y sin staging en `wp/5-simulator`. El orquestador deberá revisarlos, ejecutar las verificaciones pendientes y crear los commits desde un entorno autorizado.
