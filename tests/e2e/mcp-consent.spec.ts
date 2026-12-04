// MCP-01 (ADR-056 §3, DD-MCP-19): the consent page of the OAuth flow and Connected apps in Account settings, with the API mocked.
import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page, type Route } from './test';

const axeTags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'];
const user = { id: '00000000-0000-4000-8000-000000000001', email: 'person-a@example.invalid', emailVerified: true, createdAt: '2026-11-03T12:00:00Z' };
const query = 'response_type=code&client_id=c-1&redirect_uri=https%3A%2F%2Fclaude.ai%2Fapi%2Fmcp%2Fauth_callback&scope=resumes%3Aread+resumes%3Awrite&resource=http%3A%2F%2F127.0.0.1%3A4173%2Fmcp&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&state=s-1';
const described = { clientId: 'c-1', clientName: 'Claude', redirectHost: 'claude.ai', scopes: ['resumes:read', 'resumes:write'], resource: 'http://127.0.0.1:4173/mcp' };
const json = (route: Route, body: unknown, status = 200) => route.fulfill({ status, contentType: 'application/json', headers: { 'Set-Cookie': 'XSRF-TOKEN=e2e; Path=/' }, body: JSON.stringify(body) });

type Api = { decisions: unknown[]; revoked: string[]; authorize: string[] };

async function install(page: Page, apps = [{ id: 'a1', clientName: 'Claude', redirectHost: 'claude.ai', scopes: ['resumes:read', 'resumes:write'], connectedAt: '2026-11-21T10:00:00Z' }]): Promise<Api> {
  const api: Api = { decisions: [], revoked: [], authorize: [] };
  await page.route('**/api/v1/**', async route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (path === '/api/v1/session') return json(route, { authenticated: true, user });
    if (path === '/api/v1/oauth/consent' && request.method() === 'GET') return json(route, described);
    if (path === '/api/v1/oauth/consent' && request.method() === 'POST') { api.decisions.push(request.postDataJSON()); return route.fulfill({ status: 204 }); }
    if (path === '/api/v1/account/connected-apps') return json(route, { items: apps.filter(app => !api.revoked.includes(app.id)) });
    if (path.startsWith('/api/v1/account/connected-apps/') && request.method() === 'DELETE') { api.revoked.push(path.split('/').at(-1)!); return route.fulfill({ status: 204 }); }
    return json(route, { items: [], nextCursor: null });
  });
  await page.route('**/oauth/authorize**', route => { api.authorize.push(new URL(route.request().url()).search.slice(1)); return route.fulfill({ status: 200, contentType: 'text/html', body: '<!doctype html><title>authorized</title><p>authorized</p>' }); });
  return api;
}

test('E-01 approve records the decision and continues the same authorization request', async ({ page }) => {
  const api = await install(page);
  await page.goto(`/oauth/consent?${query}`);
  await expect(page.getByRole('heading', { level: 1, name: /connect claude/i })).toBeVisible();
  await expect(page.getByText('Your resume content will be shared with Claude and the AI service it uses.')).toBeVisible();
  await page.getByRole('button', { name: /approve/i }).click();
  await expect(page.getByText('authorized')).toBeVisible();
  expect(api.authorize).toEqual([query]);
  expect(api.decisions).toEqual([expect.objectContaining({ clientId: 'c-1', decision: 'approve', codeChallenge: 'E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM' })]);
});

test('E-02 deny records the decision and continues the same way', async ({ page }) => {
  const api = await install(page);
  await page.goto(`/oauth/consent?${query}`);
  await page.getByRole('button', { name: /deny/i }).click();
  await expect(page.getByText('authorized')).toBeVisible();
  expect(api.decisions).toEqual([expect.objectContaining({ decision: 'deny' })]);
  expect(api.authorize).toEqual([query]);
});

test('E-03 Account settings lists a connected app and disconnects it', async ({ page }) => {
  const api = await install(page);
  await page.goto('/account');
  const section = page.getByRole('region', { name: /connected apps/i });
  await expect(section.getByText('Claude', { exact: true })).toBeVisible();
  await section.getByRole('button', { name: /disconnect claude/i }).click();
  await page.getByRole('dialog').getByRole('button', { name: /^disconnect$/i }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Claude was disconnected.' })).toBeVisible();
  expect(api.revoked).toEqual(['a1']);
  await expect(section.getByText(/no apps are connected/i)).toBeVisible();
});

for (const scheme of ['light', 'dark'] as const) {
  test(`E-04 consent and connected apps are axe clean and keyboard reachable (${scheme})`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: scheme });
    await install(page);
    await page.goto(`/oauth/consent?${query}`);
    await expect(page.getByRole('button', { name: /approve/i })).toBeVisible();
    expect((await new AxeBuilder({ page }).withTags(axeTags).analyze()).violations).toEqual([]);
    const reached = new Set<string>();
    for (let i = 0; i < 25 && reached.size < 2; i++) {
      await page.keyboard.press('Tab');
      const name = await page.evaluate(() => document.activeElement?.textContent?.trim() ?? '');
      if (/^(approve|deny)$/i.test(name)) reached.add(name.toLowerCase());
    }
    expect([...reached].sort()).toEqual(['approve', 'deny']);

    await page.goto('/account');
    await expect(page.getByRole('region', { name: /connected apps/i }).getByRole('button', { name: /disconnect claude/i })).toBeVisible();
    expect((await new AxeBuilder({ page }).withTags(axeTags).analyze()).violations).toEqual([]);
    let disconnect = false;
    for (let i = 0; i < 60 && !disconnect; i++) {
      await page.keyboard.press('Tab');
      disconnect = await page.evaluate(() => /disconnect claude/i.test(document.activeElement?.getAttribute('aria-label') ?? ''));
    }
    expect(disconnect).toBe(true);
  });
}
