import { defineConfig } from "vite";

// The session cookie needs the UI and the API on the same origin, so both are proxied.
export default defineConfig({
  server: { port: 5173, strictPort: true, proxy: { "/api": "http://localhost:5080", "/simulator": "http://localhost:5080" } },
});
