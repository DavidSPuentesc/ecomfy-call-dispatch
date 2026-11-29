# Uso de IA (plantilla; la completa WP9 con hechos reales)

El enunciado exige indicar qué herramientas de IA se usaron y para qué, y que la persona pueda explicar y defender todo el código. Esta sección se llena con evidencia de `docs/reports/` y del historial de commits; no se escribe de memoria.

## Herramientas

| Herramienta | Rol | Para qué se usó |
|---|---|---|
| Claude Code | Orquestador, revisor, investigación | planificación, base (WP0), persistencia atómica (WP2), revisión cruzada, Reto 1, documentación |
| Codex | Implementador | dominio, casos de uso, API, simulador, dashboard (paquetes acotados, en worktrees separados) |

## Metodología

Contrato primero (WP0), paquetes con propiedad exclusiva de archivos, un worktree por paquete, revisión cruzada entre modelos, integración con `--no-ff`, pruebas deterministas antes de integrar. Los agentes comerciales de la simulación **no** usan IA: son bots deterministas con semilla (ADR-004).

## Qué corrigió o rechazó la persona (completar con ejemplos reales)

- (ejemplo a completar) Qué propuso la IA, por qué se descartó o corrigió y cómo se verificó.

## Qué se escribió a mano

- (completar) p. ej. la transacción de aceptación y su prueba de carrera.

## Qué no se delegó

Decisiones de arquitectura y alcance (ADRs), criterio sobre qué se implementa y qué se propone, y la defensa técnica.
