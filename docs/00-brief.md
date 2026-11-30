# 00 — Resumen del enunciado y supuestos

Fuente: "Prueba técnica Fullstack Developer — Ecomfy" (take-home, 7-9 h de desarrollo, entrega en 48-72 h, repositorio Git + documentación PDF o Markdown, defensa de 30-40 min).

## Qué se entrega

1. **Reto 1:** documento estratégico de contactabilidad de leads (`docs/reto1/`), con la respuesta a la **pregunta final** (máximo una página, al final del documento, indicando contra qué número de partida se mide el 30%).
2. **Reto 2:** MVP de distribución de llamadas en tiempo real (backend + dashboard), con simulador de telefonía.
3. Repositorio con historial de commits legible, instrucciones de ejecución, `.env.example`, diagrama de arquitectura, pruebas con un solo comando, documentación técnica (stack, decisiones, limitaciones, mejoras a producción) y declaración de qué es implementado vs. propuesto.
4. Declaración del uso de IA (qué herramienta y para qué) en el README, sección 15.

## Reto 1: texto literal del enunciado

Contexto: Ecomfy comercializa leads a agentes de seguros en EE. UU.; los agentes los contactan por teléfono con dialers y tienen baja contactabilidad (no contestan, números marcados como spam, números no reconocidos, tiempo perdido en leads que no responden).

> **Qué controla Ecomfy y qué no.** Una parte del problema ocurre fuera de nuestra plataforma: en el dialer y los números del agente, en las operadoras y en el teléfono del prospecto. En tu propuesta separa con claridad qué puede resolver Ecomfy directamente, qué depende del agente y qué depende de terceros.

Preguntas que debes resolver:

1. ¿Cuáles consideras que son las principales causas del problema de contactabilidad?
2. ¿Cómo diagnosticarías por qué las llamadas no están llegando o no están siendo contestadas?
3. ¿Qué solución tecnológica desarrollarías desde Ecomfy para abordar este problema?
4. ¿Cómo podríamos ayudar a los agentes a mejorar sus tasas de contacto?
5. ¿Qué servicios, APIs o proveedores externos integrarías?
6. ¿Cómo implementarías un sistema de seguimiento y medición de resultados?
7. ¿Cómo convertirías esta solución en un producto que podamos comercializar o incluir dentro de nuestra plataforma?
8. ¿Qué datos le pedirías a Ecomfy para validar tus hipótesis, y qué supuestos estás tomando mientras no los tienes?

Debe considerar TCPA, requisitos de consentimiento y listas Do Not Call. Entregable: diagnóstico, hipótesis, investigación de alternativas, propuesta, arquitectura o componentes, proveedores, costo aproximado por proveedor (orden de magnitud), viabilidad y complejidad, métricas (cómo se calcula cada una y de dónde sale el dato), plan de implementación y priorización. "No buscamos una presentación comercial."

Pregunta final (al final del documento, máximo una página): "Si mañana te damos la responsabilidad de mejorar la contactabilidad de nuestra plataforma en un 30%, ¿qué desarrollarías primero, cómo lo implementarías, qué medirías y por qué?" Dejar claro contra qué número de partida se mide el 30%.

## Requisitos del Reto 2 (resumen)

- **A. Agentes:** crear, listar, estado (disponible/ocupado/desconectado), campañas, productos o verticales.
- **B. Llamadas:** call id único, número de origen simulado, campaña, producto, fecha/hora, estado.
- **C. Motor:** agentes elegibles y disponibles; notificación en tiempo real; aceptar o rechazar; asignar al primero que reclama; cancelar el resto automáticamente; actualizar estado para todos; registrar eventos con marca de tiempo.
- **D. Concurrencia:** un solo ganador, sin asignaciones duplicadas, los demás reciben "ya tomada", estado consistente, garantía en el backend. Demostrar con pruebas automatizadas, un solo comando, resultado repetible.
- **E. Panel:** indicadores generales, monitoreo de llamadas, monitoreo de agentes, actualización en tiempo real, más métricas propias justificadas.

## Escenarios obligatorios

1. Dos o más agentes aceptan simultáneamente.
2. Alta concurrencia (referencia: 500 llamadas concurrentes; script y números reales).
3. Desconexión de un agente (antes de aceptar y justo después).
4. Latencia (dónde se toma cada marca de tiempo; cómo medir y optimizar).
5. Webhooks duplicados (idempotencia).
6. Ningún agente disponible (comportamiento definido e implementado).

## Decisiones de ciclo de vida que el enunciado deja abiertas (nuestros supuestos)

Ver `AGENTS.md` sección 5 y `docs/01-architecture.md`. Resumen: timbre de 30 s configurable; el ganador queda `BUSY` hasta que la llamada termina; si el prospecto cuelga sonando, la llamada pasa a `ABANDONED` y las ofertas a `CANCELLED`; sin agentes elegibles la llamada termina de inmediato como `NO_AGENT_AVAILABLE`.

## Decisiones del equipo (resultado de la mesa de consejeros)

- Un solo algoritmo implementado: **ring-all**. Round Robin con reserva, Batch y comparador de estrategias quedan como "decisiones de no hacer" justificadas (ADR-002), no como código.
- PostgreSQL como única fuente de verdad; sin Redis en el código; cómo escalar con Redis o `LISTEN/NOTIFY` se documenta.
- SSE para tiempo real y `POST` para aceptar o rechazar.
- Honestidad: lo que no está implementado se marca como propuesto.
