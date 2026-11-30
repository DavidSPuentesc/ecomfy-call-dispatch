# Reto 1 — Contactabilidad de leads: diagnóstico y propuesta

Fecha de verificación de fuentes: 29-nov-2026. Precios y regulación cambian; todo lo marcado **a validar** no se pudo confirmar en una fuente primaria en esa fecha. Ningún número de este documento es un resultado de Ecomfy: los ejemplos numéricos están marcados como **hipotéticos**.

> Las cajas "Qué preguntaría un evaluador" son material de ensayo para la defensa. Se eliminan antes de entregar.

## Trazabilidad con el enunciado

Preguntas literales del enunciado (ver `docs/00-brief.md`) y dónde se responden:

| Pregunta del enunciado | Sección |
|---|---|
| P1. ¿Cuáles consideras que son las principales causas del problema de contactabilidad? | 2, 3 |
| P2. ¿Cómo diagnosticarías por qué las llamadas no están llegando o no están siendo contestadas? | 2 (dato por capa), 6.1 (componente 1), 9 |
| P3. ¿Qué solución tecnológica desarrollarías desde Ecomfy para abordar este problema? | 6 |
| P4. ¿Cómo podríamos ayudar a los agentes a mejorar sus tasas de contacto? | 4, 5, 6.1 (componentes 2, 5 y 7), 6.4 |
| P5. ¿Qué servicios, APIs o proveedores externos integrarías? | 7 |
| P6. ¿Cómo implementarías un sistema de seguimiento y medición de resultados? | 9, 10 |
| P7. ¿Cómo convertirías esta solución en un producto que podamos comercializar o incluir dentro de nuestra plataforma? | 6.3 |
| P8. ¿Qué datos le pedirías a Ecomfy para validar tus hipótesis, y qué supuestos estás tomando mientras no los tienes? | 1 (supuestos), 11 |
| Qué controla Ecomfy, el agente y terceros | 4 |
| TCPA, consentimiento y Do Not Call | 8 |
| Pregunta final (30 %) | 12 |

| Entregable del enunciado | Sección |
|---|---|
| Diagnóstico | 2 |
| Hipótesis | 3 |
| Alternativas | 5 |
| Solución | 6 |
| Arquitectura | 6.2 |
| Proveedores | 7 |
| Costo | 7 (tabla de costos) |
| Viabilidad / complejidad | 5 (tabla) |
| Métricas con fórmula y fuente del dato | 9 |
| Plan de implementación | 10 |

---

## 1. Resumen y supuestos

Ecomfy comercializa leads de seguros a agentes en EE. UU. (dato del enunciado); los agentes llaman desde sus propios números y con su propio dialer. La contactabilidad baja se explica por varias capas en serie: número inválido, llamada bloqueada o etiquetada como spam, prospecto que no contesta un número desconocido, y llamada contestada pero sin conversación útil. Ecomfy no controla los números ni la reputación de los agentes; sí controla cuándo y cómo entrega el lead, la calidad del teléfono, el consentimiento y el diagnóstico.

Propuesta en una línea: **instrumentar el embudo primero, luego atacar lo que Ecomfy controla (velocidad al primer intento, validación del teléfono, horario), luego ayudar al agente con su reputación, y probar branded calling solo como piloto con grupo de control.**

Supuestos (a confirmar con Ecomfy, sección 11):

- S1. Los leads son de formulario web con consentimiento capturado por Ecomfy o su proveedor de leads.
- S2. Los agentes son independientes o agencias; cada uno usa su número, su operador y su dialer.
- S3. Ecomfy recibe, o puede recibir, eventos de llamada (intento, contestada, duración) desde el dialer o el CRM del agente. Si no los recibe, el primer entregable es obtenerlos.
- S4. "Contactabilidad" = conversación humana con el prospecto; la definición exacta se fija con Ecomfy (sección 9).

> **Qué preguntaría un evaluador:** "¿Por qué no empiezas comprando branded calling?" — Porque cuesta por llamada, su cobertura depende de cada operador y del teléfono del prospecto, y sin línea base no sabría si funcionó. Primero mido; luego pruebo con grupo de control.

## 2. Diagnóstico por capas del embudo

Cada capa tiene su propia pérdida y su propio dueño. Medir solo "contestó / no contestó" mezcla causas distintas.

| Capa | Qué falla | Dato que lo revela | Dueño principal |
|---|---|---|---|
| 1. Número válido | Formato erróneo, número inexistente, fijo o VoIP desconocido, número reasignado | Validación/lookup al recibir el lead; códigos SIP 404/604 o mensajes de "número no existe" | Ecomfy |
| 2. La llamada llega | Bloqueo del operador o de la app del prospecto; atestación STIR/SHAKEN baja | Códigos SIP de rechazo (p. ej. 603/608) en el CDR; tasa de llamadas de <2 s | Agente + terceros |
| 3. Etiqueta en pantalla | "Spam Likely" / "Scam Likely" o sin nombre | Monitoreo de reputación del número; reportes del agente | Terceros (analíticas), influido por el agente |
| 4. El prospecto contesta | Número desconocido, mal horario, demora desde que pidió la cotización | Tasa de contestación por franja, estado y tiempo al primer intento | Ecomfy + agente |
| 5. Conversación humana | Buzón de voz, cuelga rápido, guion pobre | Duración (umbral, p. ej. >30 s), detección de contestador, disposición del agente | Agente |

Conclusión del diagnóstico: sin datos por capa no se puede priorizar. Por eso el primer componente de la solución es el diagnóstico (sección 6).

> **Qué preguntaría un evaluador:** "¿Cómo distingues una llamada bloqueada de una no contestada?" — Por el resultado técnico de la llamada (código SIP o estado del dialer) y la duración del timbre. Si el dialer no entrega esos datos, lo marco como dato faltante y lo pido (sección 11).

## 3. Hipótesis priorizadas

Priorizadas por (impacto esperado × control de Ecomfy) / costo de validar. El impacto es una estimación cualitativa, no un dato.

| # | Hipótesis | Cómo se valida | Control de Ecomfy | Prioridad |
|---|---|---|---|---|
| H1 | El primer intento llega tarde respecto de la solicitud del lead | Distribución de "primer intento − entrega" vs. tasa de contacto | Alto (entrega y alertas) | 1 |
| H2 | Una fracción de los teléfonos es inválida, fija o reasignada | Lookup de tipo de línea y validez sobre una muestra | Alto | 1 |
| H3 | Los números de algunos agentes están etiquetados como spam | Consulta de reputación de los números de una muestra de agentes | Bajo (influye, no decide) | 2 |
| H4 | Se llama en franjas de baja contestación o en la zona horaria equivocada | Tasa de contestación por hora local del prospecto y estado | Medio (recomendación y bloqueo de horario) | 2 |
| H5 | Volumen y patrón de marcación del agente dañan su reputación | Correlación llamadas/día por número vs. etiqueta | Bajo | 3 |
| H6 | El prospecto no reconoce el número (sin aviso previo) | Piloto de SMS previo con consentimiento | Medio | 3 |
| H7 | El lead tiene poca intención (calidad de la fuente) | Tasa de contacto por fuente/campaña del lead | Alto | 3 |

> **Qué preguntaría un evaluador:** "¿Por qué H1 primero?" — Porque Ecomfy lo controla de punta a punta, es barato de medir con datos que ya tiene (hora de entrega e intento) y no depende de terceros. Si la hipótesis es falsa, lo descubro en semanas sin gastar en proveedores.

## 4. Matriz de control

| Factor | Ecomfy | Agente | Terceros |
|---|---|---|---|
| Velocidad al primer intento | Entrega inmediata, notificación, ruteo al agente disponible | Llamar cuando llega | — |
| Calidad del teléfono (formato, tipo de línea, reasignado) | Validación al recibir el lead; consulta a la base de números reasignados | — | Proveedor de lookup; base de la FCC |
| Consentimiento y su registro | Captura, texto de consentimiento, evidencia, propagación de bajas | Respetar el consentimiento recibido | Proveedor de leads (si los compra Ecomfy) |
| Horario por estado | Bloqueo/aviso por hora local del prospecto | Respetarlo en su dialer | — |
| DNC | Filtrar contra listas al entregar (si aplica) | Lista interna de no llamar, filtrado en su dialer | Registro nacional (FTC) |
| SMS de aviso | Enviarlo si hay consentimiento y registro A2P 10DLC | — | Operadoras (registro 10DLC) |
| Callback y programación | Agenda, recordatorios, ruteo | Cumplir la cita | — |
| Diagnóstico y panel | Integración de eventos, métricas por capa | Compartir datos de su dialer | Dialer/CRM del agente |
| Número que usa y su registro | Guía y automatización del registro | Lo elige, lo registra (Free Caller Registry) | — |
| Reputación del número | Monitoreo (si el agente lo autoriza) y alertas | Volumen y patrón de marcación | Hiya, First Orion, TNS (analíticas) |
| Atestación STIR/SHAKEN | — | Elige operador | Operador del agente |
| Branded calling (nombre/logo) | Piloto, contratación central si el modelo lo permite (a validar) | Debe ser el titular o autorizar | Cobertura por operador y por teléfono |
| Hábitos del prospecto | — | — | Prospecto, su teléfono y sus apps |

Puntos regulatorios explícitos: el consentimiento (TCPA), las listas DNC y los horarios son responsabilidad compartida; Ecomfy debe guardar la evidencia del consentimiento que entrega y el agente debe respetarla. Detalle en sección 8.

Límite importante: el Free Caller Registry exige que quien registra sea "el negocio que usa estos números", no un proveedor, BPO o tercero. Ecomfy **no** registra números en nombre de los agentes: los guía y les prepara los datos.

> **Qué preguntaría un evaluador:** "Si Ecomfy no controla la reputación, ¿por qué la incluyes?" — Porque puedo medirla y avisar al agente, y eso cambia su comportamiento. No prometo quitar etiquetas: las decide la analítica del operador.

## 5. Alternativas, viabilidad y complejidad

Viabilidad = qué tan probable es que Ecomfy pueda ejecutarla con su modelo de negocio. Complejidad = esfuerzo técnico y operativo. Valores cualitativos.

| Alternativa | Qué hace | Quién controla | Viabilidad | Complejidad | Comentario |
|---|---|---|---|---|---|
| Speed-to-lead (entrega + alerta + ruteo) | Reduce el tiempo al primer intento | Ecomfy | Alta | Baja-media | Usa la distribución en tiempo real del Reto 2 |
| Validación del teléfono | Descarta inválidos, marca tipo de línea, reasignados | Ecomfy | Alta | Baja | Costo por consulta; tasa de rechazo a medir |
| Horario por estado | Evita llamar fuera de franja legal o de baja contestación | Ecomfy | Alta | Baja | Requiere zona horaria del prospecto |
| Callback programado | El prospecto elige cuándo | Ecomfy + agente | Alta | Media | Depende de que el agente cumpla |
| SMS previo | Aviso "te llamará X" | Ecomfy | Media | Media | Requiere consentimiento para SMS y registro A2P 10DLC |
| Guía de registro de números | Free Caller Registry por agente | Agente | Alta | Baja | Gratuito; no garantiza quitar etiquetas |
| Monitoreo de reputación | Detecta números etiquetados | Ecomfy (con permiso del agente) | Media | Media | Telnyx Number Reputation solo EE. UU.; costo por consulta |
| STIR/SHAKEN | Autentica el origen (A/B/C) | Operador del agente | Baja para Ecomfy | — | No decide si la llamada es spam: una llamada A puede ser etiquetada |
| Branded calling | Muestra nombre/logo | Proveedor + operador | Media | Media-alta | Costo por llamada; cobertura variable; las cifras de mejora son del vendedor |
| Estrategia de marcación (reintentos, cadencia) | Más intentos en mejores franjas | Agente (Ecomfy recomienda) | Media | Baja | Más volumen puede dañar la reputación y chocar con límites estatales |
| IA (priorización de leads, mejor hora) | Ordena por probabilidad de contacto | Ecomfy | Media | Alta | Solo después de tener datos limpios; empezar con reglas simples |
| Rotación de números / neighbor spoofing | — | — | **No se recomienda** | — | Riesgo regulatorio y de reputación; evade en lugar de resolver |

> **Qué preguntaría un evaluador:** "¿Por qué no rotar números si todos lo hacen?" — Porque esconde la causa, empeora la reputación del conjunto, y la suplantación de vecinos con fines engañosos choca con la regulación. Prefiero números estables, registrados y monitoreados.

## 6. Solución propuesta

### 6.1 Componentes

1. **Diagnóstico del embudo (primero).** Ingesta de eventos de llamada del dialer/CRM del agente (webhook o exportación), modelo de datos por capa, panel con las métricas de la sección 9.
2. **Speed-to-lead.** Distribución en tiempo real del lead al agente disponible (el motor ring-all del Reto 2 es la base), notificación y medición del tiempo al primer intento.
3. **Validación del teléfono al ingreso.** Formato E.164, tipo de línea, consulta a la base de números reasignados antes de entregar; el lead se marca, no se descarta en silencio.
4. **Motor de cumplimiento.** Hora local del prospecto por estado, ventanas permitidas, registro de consentimiento y propagación de bajas.
5. **Asistencia al agente.** Guía paso a paso del Free Caller Registry, monitoreo de reputación de sus números (con autorización) y alertas.
6. **Pilotos (después).** Branded calling y SMS previo, cada uno con grupo de control.
7. **Llamadas entrantes sin agente libre.** Cola corta con contestadora o devolución de llamada cuando el prospecto llama y todos los agentes están ocupados (sección 6.4).

### 6.2 Arquitectura (propuesta, no implementada)

```
Formulario / proveedor de leads
        │  lead + consentimiento
        ▼
[Ingesta de leads] ──► [Validación teléfono] ──► proveedor lookup / base de reasignados
        │                                        
        ▼                                        
[Motor de cumplimiento] (hora local, DNC, consentimiento)
        │  lead apto
        ▼
[Distribución en tiempo real] (motor del Reto 2: ring-all, SSE)
        │  lead asignado
        ▼
Agente ── llama con su dialer ──► operador ──► prospecto
        │
        └─ eventos de llamada (webhook/CSV) ──► [Ingesta de eventos] ──► [Almacén de métricas] ──► [Panel]
                                                                           ▲
                               [Monitoreo de reputación] (Telnyx/Hiya) ────┘
```

Decisiones: PostgreSQL como fuente de verdad (igual que el Reto 2); los proveedores externos quedan detrás de adaptadores para poder cambiarlos; cada evento guarda su marca de tiempo de origen y la de recepción, para medir latencia sin confiar en un solo reloj.

> **Qué preguntaría un evaluador:** "¿Cómo obtienes los eventos si el dialer es del agente?" — Webhook si el dialer lo soporta; si no, exportación periódica o integración con el CRM. Si un agente no comparte datos, queda fuera del piloto, no se inventa su tasa.

### 6.3 Cómo se convierte en producto (propuesta)

La idea: Ecomfy no vende "llamadas", vende leads. El producto es que esos leads sean más contactables y que el agente lo pueda ver con datos.

| Capa del producto | Qué recibe el agente | Cómo se cobra (hipótesis a validar con Ecomfy) |
|---|---|---|
| Incluido en todo lead | Teléfono validado (tipo de línea, reasignado), hora local y ventana permitida, entrega en tiempo real, evidencia de consentimiento | Sin cargo extra: sube la calidad del lead y protege a Ecomfy en reclamos |
| Panel de contactabilidad | Su tasa de contacto por capa, franja y estado, comparada con el promedio anónimo de agentes similares | Incluido para quien comparte eventos de su dialer; es el incentivo para obtener los datos |
| Complemento "reputación" | Monitoreo de sus números, alertas de etiqueta spam, guía de registro | Suscripción mensual por número, con margen sobre el costo del proveedor (sección 7) |
| Complemento "llamada con marca" y SMS previo | Branded calling y aviso por SMS, contratados por Ecomfy si el modelo lo permite | Por uso (por llamada / por mensaje), solo después de un piloto con efecto medido |

Por qué en ese orden: lo incluido es barato y lo controla Ecomfy; el panel crea el canal de datos sin el cual nada se puede medir; los complementos de pago solo se venden con evidencia del piloto, no con cifras del proveedor. Dentro de la plataforma, todo cuelga del mismo flujo del Reto 2 (ingesta → validación → cumplimiento → distribución) y de adaptadores por proveedor, de modo que cambiar de Hiya a Telnyx no cambia el producto.

Riesgo comercial: si los agentes no comparten eventos del dialer, el panel y la medición quedan cojos. Mitigación: integraciones con los dialers/CRM más usados por los agentes de Ecomfy (dato a pedir, sección 11) y el panel como condición para acceder a los complementos.

### 6.4 Cuando el prospecto llama y no hay agente libre (propuesta)

Cuando el prospecto devuelve la llamada, el contacto ya está hecho: es el lead más caliente del embudo. En el motor del Reto 2 esa llamada hoy se pierde si no hay agente libre (`NO_AGENT_AVAILABLE`, o `UNANSWERED` tras 30 s de timbre). Perderla anula todo el trabajo de contactabilidad previo.

| Opción | Cuándo | Costo y riesgo |
|---|---|---|
| Cola corta con contestadora: mensaje, posición en la fila, música, y la llamada pasa al primer agente que se libere | Hay agentes elegibles conectados pero ocupados (pico corto) | Cada minuto en espera se paga al proveedor; esperas largas aumentan el abandono |
| Devolución de llamada ("marque 1 y lo llamamos") | Espera larga o incierta | Más barata que la espera, pero es una llamada saliente: consentimiento, horario y DNC (sección 8) |
| Buzón de voz | Fuera de horario o sin agentes conectados | Simple, pero se pierde la conversación inmediata |
| Desborde a otra agencia autorizada | Hay un socio con agentes elegibles libres | Requiere acuerdos comerciales, licencias por estado y aviso al prospecto |

Recomendación: cola corta con tiempo máximo y salida a devolución de llamada en cualquier momento; buzón si no hay nadie conectado. La posición y la espera se anuncian solo si son honestas: dentro del mismo grupo de agentes y como rango, no como cuenta regresiva. El diseño técnico (estados, despachador, concurrencia, costo) está en el README, sección 14.1.

Medición: llamadas entrantes rescatadas, abandono según el tiempo de espera, espera p50/p95 y costo por contacto rescatado. Una llamada que contesta la contestadora no cuenta como contacto. Antes de construirla, hace falta el dato 11 de la sección 11: si las llamadas se pierden por picos cortos, la cola ayuda; si es falta de personal sostenida, la cola solo crece.

> **Qué preguntaría un evaluador:** "¿Por qué no la implementaste en el MVP?" — Porque exige control de audio del proveedor real y añade carreras nuevas (cuelgue en espera contra oferta). En 7-9 h preferí dejar el claim atómico probado y la cola diseñada, no a medias.

## 7. Proveedores, servicios y costo aproximado

Precios publicados, en USD, verificados el 29-nov-2026. Son orden de magnitud: hay descuentos por volumen y tarifas no públicas.

| Proveedor / servicio | Precio publicado | Fuente | Notas |
|---|---|---|---|
| Free Caller Registry | Gratuito | https://www.freecallerregistry.com/ | Comparte datos con First Orion, Hiya y TNS; registra el negocio que usa los números; no garantiza quitar etiquetas |
| Telnyx Branded Calling | $50 único por marca + $50/mes por marca + $0.075 por llamada; plan Enterprise $5,000/mes | https://telnyx.com/pricing/branded-calling | La misma página tiene un ejemplo de costo calculado a $0.02/llamada que contradice la tabla: **a validar** con ventas |
| Telnyx Number Reputation | $100/mes por Enterprise; $0.10 por consulta fresca (lecturas en caché gratis); $1.00 por remediación | https://developers.telnyx.com/docs/number-reputation/pricing | Cobertura EE. UU. (la página de precios no lo dice explícitamente; inferido de la documentación) |
| Twilio Branded Calling | $0.12 por llamada | https://www.twilio.com/en-us/voice/pricing/us | Página "vigente a octubre de 2026" |
| Twilio número local | $1.15/mes; llamada saliente local $0.0140/min | https://www.twilio.com/en-us/voice/pricing/us | Referencia si se usara telefonía propia en pilotos |
| Twilio Voice Integrity | Sin precio publicado | https://www.twilio.com/en-us/voice/pricing/us | **A validar**; no se cita precio |
| Hiya Connect (Branded Call) | $99/mes (750 llamadas), $299 (2,500), $550 (5,000), $835 (10,000); pago por uso desde $0.14/llamada | https://www.hiya.com/products/connect/pricing | Cargo único de alta sin monto publicado; excedente sin tarifa publicada |
| First Orion INFORM | $31/mes (250 llamadas), $52/mes (500); plan anual desde $1,200/mes (incluye 20,000 llamadas); excedente escalonado $0.060 → $0.035 por llamada | https://firstorion.com/pricing | La página es inconsistente para 1,000 llamadas ($240 vs. $104): **a validar** |
| TNS | Cotización | — | Sin precio público |
| SMS A2P 10DLC (vía Twilio) | Registro de marca $44 único (estándar) o $4 (bajo volumen); $15 por campaña (verificación) | https://www.twilio.com/docs/messaging/compliance/a2p-10dlc | Más el costo por mensaje; tarifas de registro **a validar** en la página de precios de Twilio |
| Base de números reasignados (FCC) | Por suscripción | https://www.fcc.gov/reassigned-numbers-database | Tarifas en reassigned.us: **a validar** |

**Ejemplo de costo (hipotético, solo para mostrar el cálculo):** un piloto de branded calling con 10,000 llamadas al mes en Twilio cuesta 10,000 × $0.12 = $1,200/mes; en Hiya, el plan de 10,000 cuesta $835/mes. El costo por contacto adicional = costo del piloto / (contactos del grupo con marca − contactos esperados sin marca). Si la diferencia no es significativa, ese costo es infinito: no se escala.

> **Qué preguntaría un evaluador:** "¿Cuál proveedor elegirías?" — Ninguno antes del piloto. Elegiría por cobertura en los operadores de los prospectos de Ecomfy y por si el modelo exige que el titular del número sea el agente. El precio por llamada importa menos que el efecto medido.

## 8. Cumplimiento

No es asesoría legal; cada punto se valida con un abogado de TCPA antes de operar.

| Tema | Estado al 29-nov-2026 | Implicación para el diseño | Fuente |
|---|---|---|---|
| Consentimiento "uno a uno" de la FCC | Anulado por el 11.º Circuito (*Insurance Marketing Coalition v. FCC*), enero de 2025, antes de entrar en vigor | Sigue haciendo falta consentimiento previo expreso; guardar evidencia por lead (texto, fecha, IP, origen) | https://www.mofo.com/resources/insights/250130-eleventh-circuit-vacates-fcc-s-tcpa-one-to-one-consent-rule |
| Revocación del consentimiento ("revoke all") | El 6-ene-2026 la FCC aplazó la regla al 31-ene-2027 (DA 26-12). Luego la FCC votó en septiembre de 2026 una versión revisada: la revocación puede limitarse a la categoría de mensajes indicada y el emisor puede designar medios exclusivos de baja, con aviso. Publicada en el Federal Register el 26-oct-2026; vigente desde el **25-nov-2026** | Registro de bajas por canal y categoría; propagar bajas a todos los agentes que recibieron el lead. Plazo para honrar la baja: **a validar** | https://www.burr.com/telephone-consumer-protection-act/the-fcc-delays-effective-date-of-tcpa-revoke-all-rule-until-january-31-2027 , https://bankingjournal.aba.com/2026/10/fcc-sets-effective-date-for-revised-revoke-all-rule-provided-number-condition/ |
| Horario federal | 47 CFR 64.1200(c)(1): no iniciar solicitudes antes de las 8 a.m. ni después de las 9 p.m., hora local del destinatario | Motor de horario por la ubicación del prospecto, no del agente | https://www.law.cornell.edu/cfr/text/47/64.1200 |
| DNC nacional | Aplica a solicitudes telefónicas; excepciones con consentimiento o relación comercial (alcance **a validar**) | Filtrar o marcar al entregar; lista interna de no llamar | https://www.ftc.gov/tsr |
| Leyes estatales ("mini-TCPA") | Texas SB 140 (vigente 1-sep-2025) amplía el registro de telemarketing e incluye mensajes de texto; exige registro y depósito. Florida (s. 501.059, reformada en 2023) tiene ley propia; sus límites de horario y de intentos por día: **a validar** | Reglas por estado configurables en el motor de cumplimiento | https://www.orrick.com/en/insights/2025/08/navigating-changes-to-texas-telemarketing-law , https://www.flsenate.gov/Laws/Statutes/2023/501.059 |
| Números reasignados | La FCC opera una base (reassigned.us) con un puerto seguro limitado para quien la consulta | Consultar antes de llamar números con consentimiento antiguo | https://www.fcc.gov/reassigned-numbers-database |
| SMS | Las operadoras exigen registro A2P 10DLC (marca + campaña) para SMS desde números de 10 dígitos | El SMS previo requiere registro y consentimiento para SMS | https://www.twilio.com/docs/messaging/compliance/a2p-10dlc |
| Interpretaciones de la FCC en tribunales | *McLaughlin Chiropractic v. McKesson* (Corte Suprema, 20-jun-2025): los tribunales de distrito no están obligados por la interpretación de la FCC | Más incertidumbre en litigios; diseñar con el criterio más estricto razonable | https://www.faegredrinker.com/en/insights/publications/2025/6/supreme-court-decides-mclaughlin-chiropractic-associates-v-mckesson-corp |
| STIR/SHAKEN | Autentica el origen; una atestación A no garantiza que la llamada no se etiquete | No venderlo como solución anti-spam | https://telnyx.com/resources/phone-number-reputation |

> **Qué preguntaría un evaluador:** "¿Quién es responsable si un agente llama a un número en DNC?" — Depende del contrato y de quién inicia la llamada; por eso Ecomfy guarda evidencia de consentimiento, propaga bajas y bloquea horarios, y deja escrito qué controla cada parte. El reparto exacto lo define un abogado.

## 9. Métricas

| Métrica | Definición | Fórmula | De dónde sale el dato |
|---|---|---|---|
| Tasa de contacto (principal) | Leads con al menos una conversación humana | leads con conversación (> umbral, p. ej. 30 s, o disposición "contactado") / leads entregados | Eventos del dialer/CRM + registro de entrega de Ecomfy |
| Tiempo al primer intento | Demora desde la entrega hasta el primer intento | mediana y p90 de (t_primer_intento − t_entrega) | Entrega (Ecomfy) + intentos (dialer) |
| Intentos hasta el contacto | Esfuerzo por contacto | intentos totales de leads contactados / leads contactados | Dialer |
| Tasa de teléfonos inválidos | Calidad de origen | leads inválidos o reasignados / leads recibidos | Validación al ingreso |
| Tasa de llamadas que llegan | Llamadas no bloqueadas | intentos con timbre o respuesta / intentos | CDR / códigos SIP del dialer |
| Tasa de contestación por franja y estado | Mejor horario | contestadas / intentos, agrupado por hora local y estado | Dialer + zona horaria del lead |
| % de números con etiqueta spam | Salud de reputación | números del agente etiquetados / números monitoreados | Monitoreo de reputación (Telnyx/Hiya) |
| Efecto de branded calling | Diferencia por la marca | tasa de contacto con marca − tasa sin marca (A/B) | Piloto con grupo de control |
| Costo por contacto | Eficiencia | costo de proveedores del período / contactos del período | Facturas + tasa de contacto |
| Bajas y reclamos por 1,000 contactos (guardarraíl) | Riesgo regulatorio y de marca | (bajas + reclamos) / contactos × 1,000 | Registro de bajas, soporte |
| Conversión (guardarraíl) | Que más contacto no baje la calidad | ventas / leads entregados | CRM |

> **Qué preguntaría un evaluador:** "¿Por qué el denominador son leads entregados y no llamadas?" — Porque el negocio vende leads; si mido por llamada, un agente que marca más veces parece peor y uno que deja de llamar parece mejor.

## 10. Plan de implementación por fases

| Fase | Duración (estimada) | Entregable | Criterio para pasar de fase |
|---|---|---|---|
| 0. Instrumentación | 2-4 semanas | Ingesta de eventos, definición acordada de contacto, panel por capas | Datos de ≥ 80 % de los agentes del piloto (umbral a acordar) |
| 1. Línea base | 4-8 semanas (en paralelo con lo siguiente si hay datos históricos) | Tasa de contacto por capa, agente, estado y franja | Línea base estable semana a semana |
| 2. Lo que controla Ecomfy | 4-6 semanas | Speed-to-lead, validación de teléfono, motor de horario | Efecto medido contra control |
| 3. Asistencia al agente | 4 semanas | Guía de registro, monitoreo de reputación y alertas | Adopción por agentes; % etiquetados |
| 4. Pilotos de pago | 6-8 semanas | Branded calling y SMS previo, A/B | Efecto significativo y costo por contacto aceptable |
| 5. Escala o descarte | — | Decisión documentada por componente | Criterio de la sección 12 |

> **Qué preguntaría un evaluador:** "¿Y si Ecomfy no te da 8 semanas?" — Uso datos históricos para una línea base aproximada y lo declaro como limitación; los pilotos siguen teniendo grupo de control, que es lo que protege la conclusión.

## 11. Datos que pedimos a Ecomfy

1. Volumen mensual de leads, por fuente, campaña, producto y estado.
2. Marca de tiempo de entrega de cada lead y de cada intento de llamada (y quién la toma).
3. Resultado de cada intento: contestada, buzón, ocupado, rechazada, código SIP si existe, duración.
4. Definición actual de "contacto" y cómo se calcula hoy, si existe.
5. Lista de agentes, sus números, su operador y su dialer; si comparten datos.
6. Texto de consentimiento, cómo se guarda la evidencia y cómo se procesan las bajas.
7. Reclamos, bajas y cualquier incidente regulatorio del último año.
8. Contrato con agentes: quién es responsable de cumplimiento y de los números.
9. Si los agentes ya usan branded calling, registro o monitoreo de reputación.
10. Conversión a venta por lead, para el guardarraíl.
11. Llamadas entrantes de prospectos (devoluciones de llamada): volumen por hora, cuántas no encuentran agente libre y si esos picos son cortos o falta de personal sostenida.

Mientras no estén, valen los supuestos S1-S4 de la sección 1.

## 12. Pregunta final

> "Si mañana te damos la responsabilidad de mejorar la contactabilidad en un 30 %, ¿qué desarrollarías primero, cómo lo implementarías, qué medirías y por qué?"

**Línea base.** El 30 % se mide contra la **tasa de contacto actual de Ecomfy**: leads con al menos una conversación humana (umbral acordado, p. ej. > 30 s o disposición "contactado") / leads entregados, calculada con 4 a 8 semanas de datos reales antes de cambiar nada. Si ese dato no existe hoy, el primer entregable es instrumentarlo. Interpreto el 30 % como **mejora relativa** y lo confirmo con Ecomfy: por ejemplo (hipotético), pasar de 20 % a 26 % es +30 % relativo y +6 puntos porcentuales. Siempre reporto las dos lecturas.

**Qué construyo primero y por qué.** Lo que Ecomfy controla y puede medir sin depender de terceros: (1) diagnóstico por capas del embudo, para saber dónde se pierde el contacto; (2) velocidad al primer intento (entrega en tiempo real al agente disponible, con alerta y medición); (3) validación del teléfono y horario por estado al ingreso. Después, asistencia al agente: guía del Free Caller Registry y monitoreo de reputación de sus números. Branded calling y SMS previo solo como pilotos: cuestan por llamada o mensaje y su efecto depende de operadores y teléfonos.

**Cómo lo implemento.** Cada cambio sale como piloto con grupo de control: asignación aleatoria por agente (o por lead cuando el cambio es de Ecomfy, como la validación), una variable por vez, tamaño de muestra y duración calculados antes de empezar a partir de la línea base y del efecto mínimo que vale la pena detectar. Sin mirar resultados a mitad para decidir.

**Qué mido.** Métrica principal: tasa de contacto. Diagnósticas: tiempo al primer intento (mediana y p90), teléfonos inválidos, llamadas que llegan, % de números etiquetados. Guardarraíles: bajas y reclamos por 1,000 contactos, costo por contacto y conversión a venta. Si la tasa de contacto sube pero los guardarraíles empeoran, no cuenta como mejora.

**Qué no prometo.** No garantizo el 30 %. No prometo quitar etiquetas de spam (las deciden Hiya, First Orion, TNS y los operadores) ni que branded calling se muestre en todos los teléfonos. Parte del resultado depende del agente (su número, su dialer, su volumen) y del prospecto. No recomiendo rotar números.

**Criterio de decisión.** Un componente se escala si su efecto contra el grupo de control es estadísticamente significativo, los guardarraíles no empeoran y el costo por contacto adicional es aceptable para Ecomfy. Si no mueve la métrica, se descarta y se pasa a la siguiente hipótesis del diagnóstico. Si nada de lo que Ecomfy controla alcanza el objetivo, lo digo con datos y propongo cambiar de palanca: calidad de la fuente de leads o el modelo con los agentes.

## Fuentes

Consultadas el 29-nov-2026.

- Free Caller Registry — https://www.freecallerregistry.com/
- Telnyx, Phone number reputation (STIR/SHAKEN y etiquetas) — https://telnyx.com/resources/phone-number-reputation
- Telnyx, Branded Calling pricing — https://telnyx.com/pricing/branded-calling
- Telnyx, Number Reputation pricing — https://developers.telnyx.com/docs/number-reputation/pricing
- Twilio, Voice pricing US — https://www.twilio.com/en-us/voice/pricing/us
- Twilio, A2P 10DLC — https://www.twilio.com/docs/messaging/compliance/a2p-10dlc
- Hiya Connect pricing — https://www.hiya.com/products/connect/pricing
- First Orion pricing — https://firstorion.com/pricing
- Morrison Foerster, 11.º Circuito anula la regla uno a uno — https://www.mofo.com/resources/insights/250130-eleventh-circuit-vacates-fcc-s-tcpa-one-to-one-consent-rule
- FCC, DA 26-12 (aplazamiento de "revoke all") — https://docs.fcc.gov/public/attachments/DA-26-12A1.pdf
- Burr & Forman, aplazamiento de "revoke all" al 31-ene-2027 — https://www.burr.com/telephone-consumer-protection-act/the-fcc-delays-effective-date-of-tcpa-revoke-all-rule-until-january-31-2027
- ABA Banking Journal, vigencia de la regla revisada (25-nov-2026) — https://bankingjournal.aba.com/2026/10/fcc-sets-effective-date-for-revised-revoke-all-rule-provided-number-condition/
- 47 CFR 64.1200 (Cornell LII) — https://www.law.cornell.edu/cfr/text/47/64.1200
- FTC, Telemarketing Sales Rule — https://www.ftc.gov/tsr
- FCC, Reassigned Numbers Database — https://www.fcc.gov/reassigned-numbers-database
- Orrick, Texas SB 140 — https://www.orrick.com/en/insights/2025/08/navigating-changes-to-texas-telemarketing-law
- Florida Statutes 501.059 — https://www.flsenate.gov/Laws/Statutes/2023/501.059
- Faegre Drinker, *McLaughlin v. McKesson* — https://www.faegredrinker.com/en/insights/publications/2025/6/supreme-court-decides-mclaughlin-chiropractic-associates-v-mckesson-corp
