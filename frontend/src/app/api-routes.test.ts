import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, it } from 'vitest';

/** WI-01, WI-02 (MCP-01, DD-MCP-35): the OAuth and MCP routes of `contracts/mcp/oauth.json` reach the API; `/oauth/consent` stays an SPA route. */
const root = resolve(import.meta.dirname, '../..');
const surface = JSON.parse(readFileSync(resolve(root, '../contracts/mcp/oauth.json'), 'utf8')) as { endpoints: { method: string; path: string }[] };
const vite = readFileSync(resolve(root, 'vite.config.ts'), 'utf8');
const nginx = readFileSync(resolve(root, 'nginx.conf'), 'utf8');
const proxied = [...vite.matchAll(/'(\/[^']+)': \{ target: 'http:\/\/127\.0\.0\.1:5080'/g)].map(match => match[1]!);
const forwards = (path: string) => proxied.some(prefix => path === prefix || path.startsWith(prefix.endsWith('/') ? prefix : `${prefix}/`));

it('WI-01 the dev server forwards every OAuth and MCP route to the API, and not the consent page', () => {
  expect(surface.endpoints.length).toBeGreaterThanOrEqual(7);
  for (const { path } of surface.endpoints) expect(forwards(path), path).toBe(true);
  expect(forwards('/api/v1/session')).toBe(true);
  expect(forwards('/oauth/consent')).toBe(false);
});

it('WI-02 the web image serves the consent page from the SPA under the frame-ancestors policy', () => {
  expect(nginx).toContain('location / { try_files $uri $uri/ /index.html; }');
  expect(nginx).toMatch(/frame-ancestors 'none'/);
  expect(nginx).not.toMatch(/location[^{]*\/oauth/);
});

it('RB01 (P14, DD-P14-02) `vite preview` forwards nothing, so the fixture suite never reaches a live API', () => {
  // Vite's `preview.proxy` defaults to `server.proxy`; an explicit empty object keeps preview mocked-only.
  expect(vite).toMatch(/preview: \{[^}]*proxy: \{\}/);
});
