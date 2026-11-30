# web — dashboard y panel de agente

```
npm --prefix web run dev      # http://localhost:5173  (proxy /api -> API_URL, por defecto http://localhost:5000)
npm --prefix web test         # pruebas de lógica pura y del mock (node:test, sin dependencias extra)
npm --prefix web run build    # tsc + vite build
```

- `/` dashboard: indicadores obligatorios y extra, tabla de llamadas, tabla de agentes, controles de desarrollo (crear agente, llamada entrante, demo de carrera).
- `/agent/<id>` panel de agente: estado, ofertas con cuenta regresiva, Aceptar/Rechazar, feedback de 409, reconexión con `/api/agents/{id}/snapshot`.
- `?mock=1` en cualquier ruta: backend falso en el navegador (`mock/mockBackend.ts`) con tráfico generado, para mostrar la UI sin la API. Cada pestaña tiene su propio mundo simulado. El mock no prueba nada de concurrencia: JavaScript es de un solo hilo.
