# Carga 500 llamadas — 30-nov-2026 (corridas reales)

Comando (API en Release, `--no-launch-profile`, `ASPNETCORE_URLS=http://127.0.0.1:5000`, Postgres 16 en Docker con `max_connections=150`):

```
dotnet run -c Release --project tools/Dispatch.Simulator -- load --base-url http://127.0.0.1:5000/ --calls 500 --agents 50 --seed 42 --warmup 50 --json saturation-N.json
```

Máquina: Windows 11 (10.0.26200) x64, 8 CPUs lógicas, 16 GB RAM; API, Postgres (Docker Desktop) y simulador en la misma máquina.

| Corrida | Asignadas | dispatch p50/p95/p99 ms | claim p50/p95/p99 ms | e2e p50/p95 ms (incl. bot) | llamadas/s | ofertas/llamada | errores | reconexiones SSE | violaciones SQL |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 50 | 259.85 / 441.59 / 482.94 | 32.95 / 436.47 / 887.63 | 12316 / 13719 | 14.95 | 50 | 0 | 70 | 0 |
| 2 | 49 | 213.65 / 360.27 / 408.92 | 34.91 / 109.82 / 509.17 | 14732 / 16173 | 14.98 | 50 | 0 | 86 | 0 |
| 3 | 50 | 290.87 / 498.40 / 564.31 | 30.18 / 276.82 / 352.53 | 11573 / 13189 | 14.59 | 50 | 0 | 87 | 0 |

Lectura:
- **dispatch** = `call.received` -> `offers.created` y **claim** = `accept.received` -> `call.assigned` (marcas del servidor en `call_events`). Son el costo del servidor.
- **e2e** incluye el tiempo de reacción simulado del bot y su cola de 500 ofertas por agente: no es latencia del servidor.
- Saturación a propósito: 500 llamadas a la vez contra 50 agentes; cada agente gana una y queda `BUSY`, el resto termina `UNANSWERED` a los 30 s. ~25 000 ofertas por corrida.
- Reconexiones SSE: la ráfaga de 500 ofertas llena el buffer de 256 mensajes por suscriptor; el servidor corta ese stream (diseño de WP4) y el bot se reconecta y recupera las ofertas pendientes con el snapshot.
- Dispersión: dispatch p95 360-498 ms; el claim p99 varía mucho (353-888 ms). Hipótesis no medida: compite con la ráfaga de ofertas por el pool de 100 conexiones.
