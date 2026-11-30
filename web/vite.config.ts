import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Same-origin /api through the dev proxy: no CORS needed on the API, and SSE streams pass through.
// API_URL defaults to the http profile in src/Dispatch.Api/Properties/launchSettings.json.
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: { '/api': { target: process.env.API_URL ?? 'http://localhost:5000', changeOrigin: true } },
  },
})
