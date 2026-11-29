# Ecomfy Call Dispatch (kit de arranque)

Este directorio es el **kit de arranque** del proyecto: reglas para agentes, arquitectura, contratos, paquetes de trabajo y scripts. Todavía no contiene código de la solución; el código lo crean los agentes siguiendo este kit.

> Este README es provisional. El agente WP9 lo reemplaza al final con las instrucciones de ejecución, los números reales de carga y la lista de implementado vs. propuesto.

## Requisitos locales

- .NET SDK (LTS), Docker, Node 20+, Git, Claude Code y Codex CLI.
- Windows: usa Git Bash o WSL para los scripts `.sh`.

## Cómo empezar (10 minutos)

1. Descomprime el kit, entra en la carpeta e inicializa el repositorio: `git init -b main && git add -A && git commit -m "chore: add project kit"`.
2. Verifica herramientas: `scripts/doctor.sh`.
3. Abre Claude Code en esta carpeta y escribe `/kickoff`. Claude (orquestador) ejecuta WP0: crea la solución con `scripts/bootstrap.sh`, congela los contratos y etiqueta `contracts-v1`.
4. Escribe `/wave` para lanzar la primera ola de agentes en paralelo (worktrees separados, sin pisarse).
5. Escribe `/status` en cualquier momento; `/integrate WP<n>` cuando un paquete esté revisado.

## Mapa de documentos

| Archivo | Para qué sirve |
|---|---|
| `AGENTS.md` | Reglas compartidas (Codex y Claude): invariantes, propiedad de archivos, git |
| `CLAUDE.md` | Rol del orquestador y reglas de integración |
| `docs/00-brief.md` | Resumen del enunciado y supuestos |
| `docs/01-architecture.md` | Arquitectura, estados, esquema SQL, transacción de aceptación |
| `docs/02-contracts.md` | API REST, SSE y webhooks (se congela en WP0) |
| `docs/03-test-plan.md` | Pruebas por nombre y comandos |
| `docs/work-packages/` | Un archivo por paquete de trabajo, con olas de ejecución |
| `docs/reto1/` | Esqueleto del documento del Reto 1 y respuesta final del 30% |
| `docs/decisions/` | ADRs |

## Idiomas

Archivos para agentes (`AGENTS.md`, `CLAUDE.md`, paquetes, `.claude/`): inglés. Documentos entregables: español.
