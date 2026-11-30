# ADR-002 — Ring-all como único algoritmo; Round Robin y comparador son "decisiones de no hacer"

**Estado:** aceptada.

**Contexto.** El enunciado fija el modelo: la llamada suena a todos los agentes elegibles y gana el primero que contesta. Se evaluó un Round Robin con reserva previa (cola con estados `RESERVED`), un modo por grupos (batch) y un selector de estrategia con comparación de métricas.

**Decisión.** Se implementa solo ring-all. Round Robin y batch no se codifican.

**Razones.** (1) Contradice el requisito si se usa en lugar del modelo pedido. (2) Añade estado `RESERVED`, reasignación por expiración y más carreras que probar justo en el criterio de mayor peso. (3) Un comparador alimentado por un simulador con tiempos inventados no prueba nada sobre producción. (4) El tiempo (7-9 h) es limitado.

**Resultado (30-nov-2026).** No se agregó la interfaz de distribución: `ReceiveCall` ofrece la llamada a todos los candidatos en una sola consulta SQL. En la carga de saturación cada llamada generó 50 ofertas (una por agente), el costo esperado de ring-all (`docs/load/2026-11-30/README.md`).

**Consecuencias.** Si hay tiempo sobrante, una interfaz de distribución mínima (costo menor a 30 min) puede dejar el camino abierto, sin segunda implementación. **Cómo se defiende en la entrevista:** ring-all minimiza el tiempo de entrega y es lo pedido; su costo es más notificaciones por llamada y favorecer a agentes rápidos. Se mide con "ofertas por llamada" y "claims perdidos". La alternativa de reserva (round robin) o la distribución por grupos se evalúa en producción con un experimento A/B sobre datos reales.
