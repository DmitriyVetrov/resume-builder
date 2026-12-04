import { fileURLToPath, URL } from 'node:url';
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
  // MCP-01 (DD-MCP-35): the OAuth and MCP routes of `contracts/mcp/oauth.json` go to the API too; `/oauth/consent` stays in the SPA.
  server: {
    proxy: {
      '/api/v1': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/mcp': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/oauth/authorize': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/oauth/token': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/oauth/register': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/oauth/revoke': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/.well-known/oauth-authorization-server': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
      '/.well-known/oauth-protected-resource': { target: 'http://127.0.0.1:5080', changeOrigin: false, headers: { 'X-Forwarded-Proto': 'https' } },
    },
  },
  // DD-P13-18: the web image's policy, so every fixture E2E test runs under it. `vite` (dev) is unaffected.
  // P14 DD-P14-02: `preview.proxy` defaults to `server.proxy`; empty, so the mocked fixture suite never reaches a live API.
  preview: { proxy: {}, headers: { 'Content-Security-Policy': "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; font-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'" } },
  test: { environment: 'jsdom', setupFiles: ['./src/test/setup.ts'] },
});
