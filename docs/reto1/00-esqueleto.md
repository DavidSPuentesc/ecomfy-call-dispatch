# Reto 1 — Esqueleto del documento (lo completa WP8)

Escribir en español, con criterio técnico, sin tono comercial. Cada afirmación factual lleva fuente. Todo lo que no se pudo verificar se marca "a validar". Mantener la distinción: **qué controla Ecomfy / qué depende del agente / qué depende de terceros**.

## Estructura obligatoria

1. Resumen y supuestos
2. Diagnóstico por capas del embudo de contacto (número válido -> llamada que llega -> etiqueta -> contesta -> conversación humana)
3. Hipótesis priorizadas de causas
4. Matriz de control (Ecomfy / agente / terceros)
5. Alternativas con viabilidad y complejidad (Branded Calling, reputación, STIR/SHAKEN, estrategias de marcación, callback, SMS previo, horarios, IA)
6. Solución propuesta, componentes y arquitectura
7. Proveedores, servicios y costo aproximado (orden de magnitud, con fuente y fecha)
8. Cumplimiento (TCPA, DNC, horarios por estado, consentimiento, opt-out)
9. Métricas: definición, fórmula y de dónde sale el dato
10. Plan de implementación y priorización por fases
11. Datos que pedimos a Ecomfy para validar hipótesis y supuestos mientras no los tenemos
12. **Pregunta final** (máximo una página): ver `docs/reto1/01-pregunta-final.md`

## Matriz de control (punto de partida)

- **Ecomfy:** velocidad al primer intento (speed-to-lead), verificación y calidad del teléfono (formato, móvil/fijo/VoIP), consentimiento y horario por estado, SMS de aviso (si hay consentimiento), callback y programación, diagnóstico y panel.
- **Agente:** el número que usa y su reputación, registro del número, dialer, volumen y patrón de marcación, atestación STIR/SHAKEN del operador que contrata, guiones.
- **Terceros:** analíticas de operadoras (Hiya, First Orion, TNS), cobertura del branded calling, el teléfono y los hábitos del prospecto.

## Hechos verificados por la mesa de consejeros (noviembre de 2026; **revalidar antes de entregar**)

> Revalidados por WP8 el 29-nov-2026; el estado vigente está en `02-documento.md` (secciones 7 y 8). Correcciones: la regla revisada de "revoke all" se votó en septiembre de 2026 (fecha exacta a validar, no el 9-sep), se publicó el 26-oct-2026 y rige desde el 25-nov-2026; el excedente de First Orion es escalonado ($0.060 a $0.035), no un $0.06 fijo; el plan de $1,200/mes de First Orion es anual e incluye 20,000 llamadas; la fuente bytebacklaw.com devolvió 403 y se reemplazó por fuentes de Texas y Florida.

- **Free Caller Registry:** gratuito; comparte datos con First Orion, Hiya y TNS; exige certificar ser el negocio que usa los números (no un proveedor, BPO o tercero); verificación de correo, propósito de llamada y volumen mensual; no garantiza remover etiquetas. Fuente: https://www.freecallerregistry.com/ . Implicación: lo registra cada agente o agencia; Ecomfy solo guía y automatiza el proceso.
- **STIR/SHAKEN:** autentica origen (atestación A/B/C), no determina si la llamada es spam; una llamada con atestación A puede mostrarse como "Spam Likely". Fuente: https://telnyx.com/resources/phone-number-reputation
- **Costos de referencia:** Telnyx Branded Calling $50 alta + $50/mes por marca + $0.075 por llamada (https://telnyx.com/pricing/branded-calling); Telnyx Number Reputation $100/mes Enterprise, $0.10 por consulta fresca, $1 por remediación, solo EE. UU. (https://developers.telnyx.com/docs/number-reputation/pricing); Twilio Branded Calling $0.12/llamada y números locales $1.15/mes (https://www.twilio.com/voice/pricing/us); Hiya Connect desde ~$99/mes o $0.14/llamada (agregador, validar: https://hiya.com/products/connect/pricing); First Orion desde ~$31/mes, plan de $1,200/mes y $0.06 extra por llamada (https://firstorion.com/pricing); TNS: cotizar. Voice Integrity de Twilio: no verificado, no citar precio.
- **Regulación (validar con abogado):** la regla FCC de consentimiento uno a uno fue anulada por el 11º Circuito el 24-ene-2025; "revoke all" se aplazó a 31-ene-2027 y la FCC adoptó el 9-sep-2026 una versión reducida con efecto hacia fines de noviembre de 2026 (fuentes: https://www.mofo.com/resources/insights/250130-eleventh-circuit-vacates-fcc-s-tcpa-one-to-one-consent-rule , https://docs.fcc.gov/public/attachments/DA-26-12A1.pdf ). Florida y Texas tienen leyes estatales de telemarketing (https://www.bytebacklaw.com/2026/07/looking-back-on-the-last-year-of-state-level-tcpa-updates/). **No verificados:** horario federal 8 a.m.-9 p.m. hora del llamado, base de números reasignados, registro A2P 10DLC para SMS, McLaughlin v. McKesson.
- Las cifras de "mejora de respuesta" con branded calling son de los proveedores: tratarlas como dato del vendedor, no como evidencia.
- **No recomendar** rotación de números ni neighbor spoofing. No prometer que el registro elimine etiquetas. Ecomfy no registra números en nombre de agentes.

## Métricas sugeridas (fórmula y fuente)

- Tasa de contacto = leads con conversación humana / leads asignados (CDR del dialer o webhooks).
- Tiempo al primer intento (mediana y p90) = primer intento - entrega del lead.
- Intentos por lead hasta el contacto.
- Tasa de respuesta por franja horaria y estado.
- % de números del agente con etiqueta spam (monitoreo de reputación).
- Tasa de contacto con marca vs. sin marca (A/B).
- Costo por contacto = costo de proveedores / contactos.
- Reclamos y bajas por 1,000 contactos.
