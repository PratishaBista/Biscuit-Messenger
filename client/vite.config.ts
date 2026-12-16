import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// The browser only ever talks to one origin, so the session cookie stays first-party (SameSite=Strict) and no CORS
// is needed. Here the dev server forwards API traffic; in production the reverse proxy does the same.
const api = {
  target: process.env.API_PROXY_TARGET ?? 'https://localhost:5001',
  secure: false, // the API's local development certificate
}

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    allowedHosts: ['.ts.net'], // opened from a phone through Tailscale
    proxy: {
      '/api': api,
      '/uploads': api,
      '/hubs': { ...api, ws: true },
    },
  },
})
