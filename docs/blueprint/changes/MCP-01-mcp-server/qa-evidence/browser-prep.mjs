import { createHash, randomBytes } from 'node:crypto';
const BASE = 'http://localhost:4192', MAIL = 'http://127.0.0.1:8025';
const jar = new Map();
async function web(path, init = {}) { const h = new Headers(init.headers); if (jar.size) h.set('Cookie', [...jar].map(([k, v]) => `${k}=${v}`).join('; '));
  const r = await fetch(BASE + path, { ...init, headers: h, redirect: 'manual' }); for (const l of r.headers.getSetCookie()) { const [p] = l.split(';'); const i = p.indexOf('='); jar.set(p.slice(0, i), p.slice(i + 1)); } return r; }
const api = (path, body) => web('/api/v1' + path, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': decodeURIComponent(jar.get('XSRF-TOKEN') ?? '') }, body: JSON.stringify(body) });
const email = `mcp01-browser-${Date.now()}@example.invalid`, password = 'qa-password-12345';
await web('/api/v1/session'); await api('/auth/sign-up', { email, password });
let token = null;
for (let i = 0; i < 300 && !token; i++) { const l = await (await fetch(`${MAIL}/api/v1/search?query=to:${encodeURIComponent(email)}`)).json();
  if (l.messages?.length) { const m = await (await fetch(`${MAIL}/api/v1/message/${l.messages[0].ID}`)).json(); token = /#(?:t|token)=([^\s&"]+)/.exec(m.Text ?? m.HTML)?.[1] ?? null; }
  if (!token) await new Promise(r => setTimeout(r, 300)); }
await api('/auth/verify-email', { token });
const reg = await (await fetch(BASE + '/oauth/register', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ client_name: 'Claude', redirect_uris: ['http://127.0.0.1:9999/cb'], grant_types: ['authorization_code', 'refresh_token'], token_endpoint_auth_method: 'none' }) })).json();
const c = createHash('sha256').update(randomBytes(32).toString('base64url')).digest('base64url');
const q = new URLSearchParams({ response_type: 'code', client_id: reg.client_id, redirect_uri: 'http://127.0.0.1:9999/cb', scope: 'resumes:read resumes:write', resource: `${BASE}/mcp`, code_challenge: c, code_challenge_method: 'S256', state: 'browser' });
console.log(JSON.stringify({ email, password, authorize: `${BASE}/oauth/authorize?${q}` }));
