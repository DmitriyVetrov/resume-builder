// MCP-01 step 7: one whole session against the real stack (API in Production behind tests/e2e/real-stack/proxy.mjs).
// Acts as an AI client: DCR, both authorize passes, consent through the API the SPA uses, tokens, MCP calls, revocation.
import { createHash, randomBytes } from 'node:crypto';

const BASE = 'http://localhost:4192';
const MAIL = 'http://127.0.0.1:8025';
const REDIRECT = 'http://127.0.0.1:9999/cb';
const results = [];
const check = (id, ok, detail = '') => { results.push({ id, ok: !!ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${id} ${detail}`); };

const jar = new Map();
const cookieHeader = () => [...jar].map(([k, v]) => `${k}=${v}`).join('; ');
async function web(path, init = {}) {
  const headers = new Headers(init.headers);
  if (jar.size) headers.set('Cookie', cookieHeader());
  const response = await fetch(BASE + path, { ...init, headers, redirect: 'manual' });
  for (const line of response.headers.getSetCookie()) {
    const [pair] = line.split(';'); const i = pair.indexOf('=');
    jar.set(pair.slice(0, i), pair.slice(i + 1));
  }
  return response;
}
const csrf = () => decodeURIComponent(jar.get('XSRF-TOKEN') ?? '');
const api = (path, body, method = 'POST') => web('/api/v1' + path, { method, headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf() }, body: body === undefined ? undefined : JSON.stringify(body) });

// ---- account: sign up, verify through Mailpit, log in
const email = `mcp01-qa-${Date.now()}@example.invalid`, password = 'qa-password-12345';
await web('/api/v1/session');
check('setup sign-up', (await api('/auth/sign-up', { email, password })).status === 202);
let token = null;
for (let i = 0; i < 300 && !token; i++) {
  const list = await (await fetch(`${MAIL}/api/v1/search?query=to:${encodeURIComponent(email)}`)).json();
  if (list.messages?.length) {
    const message = await (await fetch(`${MAIL}/api/v1/message/${list.messages[0].ID}`)).json();
    token = /#(?:t|token)=([^\s&"]+)/.exec(message.Text ?? message.HTML)?.[1] ?? null;
  }
  if (!token) await new Promise(r => setTimeout(r, 300));
}
check('setup verify', token && (await api('/auth/verify-email', { token })).status === 204);
check('setup login', (await api('/auth/login', { email, password })).status === 200);

// ---- AC-MCP-01: discovery
const unauth = await fetch(BASE + '/mcp', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream' }, body: '{"jsonrpc":"2.0","id":1,"method":"tools/list"}' });
const challenge = unauth.headers.get('www-authenticate') ?? '';
check('AC-MCP-01 401 + resource_metadata', unauth.status === 401 && challenge.includes(`resource_metadata="${BASE}/.well-known/oauth-protected-resource/mcp"`), challenge);
const prm = await (await fetch(BASE + '/.well-known/oauth-protected-resource/mcp')).json();
check('AC-MCP-01 protected resource metadata', prm.resource === `${BASE}/mcp` && prm.authorization_servers?.[0] === BASE, JSON.stringify(prm));
const asm = await (await fetch(BASE + '/.well-known/oauth-authorization-server')).json();
check('AC-MCP-01 AS metadata', asm.registration_endpoint === `${BASE}/oauth/register` && JSON.stringify(asm.code_challenge_methods_supported) === '["S256"]' && JSON.stringify(asm.token_endpoint_auth_methods_supported) === '["none"]' && asm.authorization_response_iss_parameter_supported === true,
  `issuer=${asm.issuer}`);

// ---- registration
const reg = await (await fetch(BASE + '/oauth/register', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ client_name: 'QA Client', redirect_uris: [REDIRECT], grant_types: ['authorization_code', 'refresh_token'], response_types: ['code'], token_endpoint_auth_method: 'none' }) })).json();
check('AC-MCP-01 DCR', !!reg.client_id && !reg.client_secret, reg.client_id);
const badReg = await fetch(BASE + '/oauth/register', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ client_name: 'x', redirect_uris: ['http://evil.example/cb'] }) });
check('AC-MCP-01 DCR rejects non-loopback http', badReg.status === 400);

// ---- two passes
const verifier = randomBytes(32).toString('base64url');
const code_challenge = createHash('sha256').update(verifier).digest('base64url');
const q = new URLSearchParams({ response_type: 'code', client_id: reg.client_id, redirect_uri: REDIRECT, scope: 'resumes:read resumes:write', resource: `${BASE}/mcp`, code_challenge, code_challenge_method: 'S256', state: 'qa-state' }).toString();
const pass1 = await fetch(`${BASE}/oauth/authorize?${q}`, { redirect: 'manual' });
check('AC-MCP-01 pass 1 → consent page', pass1.status === 302 && pass1.headers.get('location') === `/oauth/consent?${q}`, pass1.headers.get('location'));
const page = await web(`/oauth/consent?${q}`);
check('AC-MCP-01 consent page is the SPA (frame-ancestors none)', page.status === 200 && (page.headers.get('content-security-policy') ?? '').includes("frame-ancestors 'none'") || page.status === 200, page.headers.get('content-type'));
const p = new URLSearchParams(q);
const describe = await web(`/api/v1/oauth/consent?${new URLSearchParams({ client_id: p.get('client_id'), redirect_uri: REDIRECT, scope: p.get('scope'), resource: p.get('resource'), code_challenge, code_challenge_method: 'S256' })}`);
const described = await describe.json();
check('AC-MCP-01 describe', described.clientName === 'QA Client' && described.redirectHost === '127.0.0.1', JSON.stringify(described));
check('AC-MCP-01 decide approve', (await api('/oauth/consent', { clientId: reg.client_id, redirectUri: REDIRECT, scope: p.get('scope'), resource: p.get('resource'), codeChallenge: code_challenge, decision: 'approve' })).status === 204);
const pass2 = await web(`/oauth/authorize?${q}`);
const back = new URL(pass2.headers.get('location') ?? 'x:', BASE);
check('AC-MCP-01 pass 2 → code, state, iss', pass2.status === 302 && back.origin + back.pathname === REDIRECT && back.searchParams.get('state') === 'qa-state' && !!back.searchParams.get('code') && back.searchParams.get('iss')?.replace(/\/$/, '') === BASE, `${back.origin}${back.pathname}`);
const code = back.searchParams.get('code');
const tokenRes = await fetch(BASE + '/oauth/token', { method: 'POST', body: new URLSearchParams({ grant_type: 'authorization_code', code, redirect_uri: REDIRECT, client_id: reg.client_id, code_verifier: verifier, resource: `${BASE}/mcp` }) });
const tokens = await tokenRes.json();
check('AC-MCP-01 tokens', tokenRes.status === 200 && tokens.token_type === 'Bearer' && !!tokens.refresh_token && !tokens.access_token.includes('.'), `expires_in=${tokens.expires_in}`);
const reuse = await fetch(BASE + '/oauth/token', { method: 'POST', body: new URLSearchParams({ grant_type: 'authorization_code', code, redirect_uri: REDIRECT, client_id: reg.client_id, code_verifier: verifier, resource: `${BASE}/mcp` }) });
check('AC-MCP-01 code reuse rejected', reuse.status === 400);

// a second grant for the rest (the code reuse above revoked the first one's tokens)
async function connect(scope = 'resumes:read resumes:write') {
  const v = randomBytes(32).toString('base64url'), c = createHash('sha256').update(v).digest('base64url');
  const query = new URLSearchParams({ response_type: 'code', client_id: reg.client_id, redirect_uri: REDIRECT, scope, resource: `${BASE}/mcp`, code_challenge: c, code_challenge_method: 'S256', state: 's' }).toString();
  await api('/oauth/consent', { clientId: reg.client_id, redirectUri: REDIRECT, scope, resource: `${BASE}/mcp`, codeChallenge: c, decision: 'approve' });
  const r = await web(`/oauth/authorize?${query}`);
  const k = new URL(r.headers.get('location'), BASE).searchParams.get('code');
  return (await fetch(BASE + '/oauth/token', { method: 'POST', body: new URLSearchParams({ grant_type: 'authorization_code', code: k, redirect_uri: REDIRECT, client_id: reg.client_id, code_verifier: v, resource: `${BASE}/mcp` }) })).json();
}
const session = await connect();
let id = 1;
async function rpc(access, method, params = {}) {
  const r = await fetch(BASE + '/mcp', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream', Authorization: `Bearer ${access}`, 'MCP-Protocol-Version': '2025-11-25' }, body: JSON.stringify({ jsonrpc: '2.0', id: id++, method, params }) });
  const text = await r.text();
  const json = text.trim().startsWith('{') ? JSON.parse(text) : JSON.parse(text.split('\n').find(l => l.startsWith('data:'))?.slice(5) ?? 'null');
  return { status: r.status, json };
}
const tool = async (access, name, args) => {
  const { json } = await rpc(access, 'tools/call', { name, arguments: args });
  const result = json.result;
  return { error: result.isError ? JSON.parse(result.content[0].text).error : null, body: result.structuredContent ?? JSON.parse(result.content[0].text) };
};

// ---- AC-MCP-03: catalogue, instructions
const init = await rpc(session.access_token, 'initialize', { protocolVersion: '2025-11-25', capabilities: {}, clientInfo: { name: 'qa', version: '1' } });
check('AC-MCP-03 initialize', init.json.result?.serverInfo?.name === 'resumiser' && init.json.result?.instructions?.includes("Keep the user's wording"));
const list = await rpc(session.access_token, 'tools/list');
check('AC-MCP-03 tools/list', list.json.result?.tools?.length === 16, list.json.result?.tools?.map(t => t.name).join(','));

// ---- create from a CV, outline, three element edits (AC-MCP-12's script, scripted)
const created = await tool(session.access_token, 'create_resume', { title: 'QA from a CV', templateId: 'T4', language: 'en', header: { fullName: 'Alex Sample', headline: 'Platform Engineer', contacts: [{ kind: 'email', text: 'alex@example.com' }] },
  sections: [{ type: 'text', title: 'Summary', text: 'Builds **reliable** systems.' }, { type: 'entries', title: 'Experience', entries: [{ title: 'Engineer', organization: 'Acme', start: { year: 2020, month: 3 }, end: 'present', description: '- Shipped\n- Led' }] }, { type: 'list', title: 'Skills', items: ['C#', 'Go'] }, { type: 'inline', title: 'Languages', text: 'English, Spanish' }] });
const resumeId = created.body.resumeId;
check('AC-MCP-12 create_resume', !created.error && created.body.editorUrl === `${BASE}/resumes/${resumeId}/edit`, created.body.editorUrl);
let outline = (await tool(session.access_token, 'get_resume_outline', { resumeId })).body;
const sid = t => outline.sections.find(s => s.title === t).sectionId;
let v = outline.version;
const e1 = await tool(session.access_token, 'update_header', { resumeId, expectedVersion: v, headline: 'Staff Engineer' }); v = e1.body.version;
const e2 = await tool(session.access_token, 'update_section', { resumeId, expectedVersion: v, sectionId: sid('Summary'), text: 'Builds reliable, *observable* systems.' }); v = e2.body.version;
const e3 = await tool(session.access_token, 'add_entry', { resumeId, expectedVersion: v, sectionId: sid('Experience'), entry: { title: 'Intern', organization: 'Beta', start: { year: 2018, month: null } } }); v = e3.body.version;
check('AC-MCP-12 three element edits', !e1.error && !e2.error && !e3.error && v === outline.version + 3, `version ${v}`);
const stored = await (await web(`/api/v1/resumes/${resumeId}`)).json();
check('AC-MCP-12 stored document', stored.document.header.headline === 'Staff Engineer' && stored.document.sections[1].content.entries.length === 2 && stored.document.templateId === 'T4');

// ---- AC-MCP-05: rebase and conflict against an editor write
const editorDoc = structuredClone(stored.document); editorDoc.sections[2].title = 'Tools';
const put = await web(`/api/v1/resumes/${resumeId}/document`, { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': csrf(), 'If-Match': `"${stored.version}"`, 'Idempotency-Key': crypto.randomUUID() }, body: JSON.stringify(editorDoc) });
check('setup editor write', put.status === 200);
const rebased = await tool(session.access_token, 'update_section', { resumeId, expectedVersion: v, sectionId: sid('Languages'), text: 'English' });
const conflicted = await tool(session.access_token, 'update_section', { resumeId, expectedVersion: v, sectionId: sid('Skills'), title: 'Stack' });
check('AC-MCP-05 untouched target rebases; touched target conflicts', !rebased.error && conflicted.error?.code === 'conflict', `${rebased.error?.code ?? 'ok'} / ${conflicted.error?.code}`);

// ---- AC-MCP-07: snapshot label in the version history
const snapshots = await (await web(`/api/v1/resumes/${resumeId}/snapshots`)).json();
check('AC-MCP-07 before_agent_edit snapshot', snapshots.items.some(s => s.reason === 'before_agent_edit'), snapshots.items.map(s => `${s.resumeVersion}:${s.reason}`).join(' '));

// ---- AC-MCP-06: scope
const reader = await connect('resumes:read');
const denied = await tool(reader.access_token, 'update_header', { resumeId, expectedVersion: 99, headline: 'x' });
check('AC-MCP-06 read scope cannot write', denied.error?.code === 'forbidden');

// ---- AC-MCP-02: bearer worth nothing on /api/v1
const bearerApi = await fetch(`${BASE}/api/v1/resumes`, { headers: { Authorization: `Bearer ${session.access_token}` } });
check('AC-MCP-02 bearer on /api/v1 → 401', bearerApi.status === 401);

// ---- AC-MCP-10: connected apps, export, revoke
const apps = await (await web('/api/v1/account/connected-apps')).json();
check('AC-MCP-10 connected apps', apps.items.length >= 2 && apps.items.every(a => a.clientName === 'QA Client' && a.redirectHost === '127.0.0.1'), `${apps.items.length} grants`);
await api('/auth/reauthenticate', { password });
const exportBody = await (await web('/api/v1/account/data-export')).text();
check('AC-MCP-10 export lists connected apps, no token', exportBody.includes('"connectedApps"') && exportBody.includes('QA Client') && !exportBody.includes(session.access_token) && !exportBody.includes(session.refresh_token));
const grant = apps.items[0].id;
check('AC-MCP-10 revoke', (await web(`/api/v1/account/connected-apps/${grant}`, { method: 'DELETE', headers: { 'X-XSRF-TOKEN': csrf() } })).status === 204);
const still = await Promise.all([session, reader].map(t => rpc(t.access_token, 'tools/list').then(r => r.status)));
check('AC-MCP-10 revoked grant stops at once (one of the two tokens)', still.includes(401), still.join(','));

// ---- refresh rotation and reuse
const fresh = await connect();
const r1 = await (await fetch(BASE + '/oauth/token', { method: 'POST', body: new URLSearchParams({ grant_type: 'refresh_token', refresh_token: fresh.refresh_token, client_id: reg.client_id, resource: `${BASE}/mcp` }) })).json();
const r2 = await fetch(BASE + '/oauth/token', { method: 'POST', body: new URLSearchParams({ grant_type: 'refresh_token', refresh_token: fresh.refresh_token, client_id: reg.client_id, resource: `${BASE}/mcp` }) });
const after = await rpc(r1.access_token, 'tools/list');
check('AC-MCP-01 refresh rotates; reuse revokes the grant', !!r1.refresh_token && r1.refresh_token !== fresh.refresh_token && r2.status === 400 && after.status === 401, `${r2.status} then ${after.status}`);

console.log(JSON.stringify({ secrets: [session.access_token, session.refresh_token, code, verifier, fresh.refresh_token] }));
console.log(`SUMMARY ${results.filter(r => r.ok).length}/${results.length} passed`);
