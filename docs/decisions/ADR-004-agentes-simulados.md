# ADR-004 — Agentes comerciales simulados con parámetros, sin IA, y simulación sin SIM

**Estado:** aceptada.

**Decisión.** Los "agentes comerciales" son bots deterministas del simulador con perfil configurable (tiempo de respuesta, probabilidad de aceptar, desconexión), semilla fija y reloj inyectable. No se usa ningún LLM en la simulación. La telefonía se simula con un endpoint de webhook `simulated` y un adaptador `SimulatedProvider` detrás de `ITelephonyProvider`.

**Perfiles iniciales (parámetros, no estadísticas reales).** rápido (100-500 ms, acepta), lento (5-10 s), manual (controlado desde el panel del agente), y banderas de caos: desconexión, webhook duplicado, notificación retrasada.

**Consecuencias.** Pruebas deterministas y gratuitas. La separación de agentes de desarrollo (Codex/Claude) y agentes comerciales (entidades del sistema) queda explícita en la documentación. Las latencias de red reales no se miden (limitación declarada).
