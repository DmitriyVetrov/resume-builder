// P14: every screen of the application with a contract-shaped fixture API, for the cross-screen sweeps
// (responsive.spec.ts, a11y-audit.spec.ts, visual.spec.ts).
import { EditorApi, RESUME_ID, USER_A } from './editor-fixture';
import type { Page, Route } from './test';
import { expect } from './test';

export type Screen = { name: string; path: string; signedIn: boolean; heading: RegExp };

const consentQuery = 'response_type=code&client_id=c-1&redirect_uri=https%3A%2F%2Fclaude.ai%2Fapi%2Fmcp%2Fauth_callback&scope=resumes%3Aread+resumes%3Awrite&resource=http%3A%2F%2F127.0.0.1%3A4173%2Fmcp&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&state=s-1';

export const SCREENS: Screen[] = [
  { name: 'landing', path: '/', signedIn: false, heading: /^Resumiser$/ },
  { name: 'sign-up', path: '/sign-up', signedIn: false, heading: /sign up|create/i },
  { name: 'login', path: '/login', signedIn: false, heading: /log in/i },
  { name: 'verify-email', path: '/verify-email', signedIn: false, heading: /verif/i },
  { name: 'reset-password', path: '/reset-password', signedIn: false, heading: /reset/i },
  { name: 'reset-confirm', path: '/reset-password/confirm#token=synthetic-token', signedIn: false, heading: /password/i },
  { name: 'library', path: '/resumes', signedIn: true, heading: /^Resumes$/ },
  { name: 'trash', path: '/resumes/trash', signedIn: true, heading: /^Resumes$/ },
  { name: 'import', path: '/resumes/import', signedIn: true, heading: /^Import a CV$/ },
  { name: 'consent', path: `/oauth/consent?${consentQuery}`, signedIn: true, heading: /connect claude/i },
  { name: 'editor', path: `/resumes/${RESUME_ID}/edit`, signedIn: true, heading: /^Resume editor$/ },
  { name: 'account', path: '/account', signedIn: true, heading: /^Account settings$/ },
  { name: 'not-found', path: '/nowhere', signedIn: false, heading: /^Page not found$/ },
];

/** The main screens with a visual baseline (DD-P14-07). */
export const VISUAL = ['landing', 'sign-up', 'login', 'library', 'trash', 'import', 'editor', 'account'];
export const byName = (name: string) => SCREENS.find(screen => screen.name === name)!;

const json = (route: Route, body: unknown, status = 200) => route.fulfill({ status, contentType: 'application/json', headers: { 'Cache-Control': 'no-store' }, body: JSON.stringify(body) });

/** `EditorApi` for the session, resumes and editor; the account and consent answers on top, as the contract shapes them. */
export async function installScreens(page: Page, signedIn: boolean): Promise<EditorApi> {
  const api = new EditorApi();
  api.signedIn = signedIn;
  api.listed = true;
  await api.install(page);
  // Registered after `EditorApi`, so these are tried first.
  await page.route('**/api/v1/account/connected-apps', route => json(route, { items: [{ id: 'a1', clientName: 'Claude', redirectHost: 'claude.ai', scopes: ['resumes:read', 'resumes:write'], connectedAt: '2026-11-21T10:00:00Z' }] }));
  await page.route('**/api/v1/oauth/consent?**', route => json(route, { clientId: 'c-1', clientName: 'Claude', redirectHost: 'claude.ai', scopes: ['resumes:read', 'resumes:write'], resource: 'http://127.0.0.1:4173/mcp' }));
  await page.route('**/api/v1/resumes?**', route => {
    const url = new URL(route.request().url());
    if (route.request().method() !== 'GET' || url.searchParams.get('state') !== 'trashed') return route.fallback();
    return json(route, { items: [{ id: '01934f6e-7a2b-7c3d-8e4f-300000000001', ownerId: USER_A, title: 'Old CV', templateId: 'T1', version: 4, createdAt: '2026-09-01T09:00:00.000Z', updatedAt: '2026-10-01T09:00:00.000Z', deletedAt: '2026-11-01T09:00:00.000Z', purgeAt: '2026-12-01T09:00:00.000Z' }], nextCursor: null });
  });
  return api;
}

export async function openScreen(page: Page, screen: Screen): Promise<EditorApi> {
  const api = await installScreens(page, screen.signedIn);
  await page.goto(screen.path);
  await expect(page.getByRole('heading', { level: 1, name: screen.heading })).toBeAttached();
  if (screen.name === 'editor') {
    await expect(page.getByRole('textbox', { name: 'Resume title' })).toBeVisible();
    if ((page.viewportSize()?.width ?? 0) >= 1024) await expect(page.locator('[data-page-sheet]').first()).toBeVisible({ timeout: 15_000 });
  }
  if (screen.name === 'library') await expect(page.getByRole('article')).toHaveCount(1);
  if (screen.name === 'trash') await expect(page.getByRole('heading', { level: 2, name: 'Old CV' })).toBeVisible();
  return api;
}

export async function setTheme(page: Page, theme: 'light' | 'dark') {
  await page.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' });
}

/** No horizontal page scroll (RV01). */
export async function noHorizontalOverflow(page: Page) {
  const sizes = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }));
  expect(sizes.scroll, `page scrolls horizontally: ${sizes.scroll} > ${sizes.client}`).toBeLessThanOrEqual(sizes.client);
}
