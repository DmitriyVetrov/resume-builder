import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SessionProvider } from '../account/session';
import { ConsentPage } from './ConsentPage';
import { navigateTo } from './navigate';

vi.mock('./navigate', () => ({ navigateTo: vi.fn() }));

const signedIn = { authenticated: true, user: { id: '00000000-0000-4000-8000-000000000001', email: 'person-a@example.invalid', emailVerified: true, createdAt: '2026-11-03T12:00:00Z' } };
const query = 'response_type=code&client_id=c-1&redirect_uri=https%3A%2F%2Fclaude.ai%2Fapi%2Fmcp%2Fauth_callback&scope=resumes%3Aread+resumes%3Awrite&resource=https%3A%2F%2Fapp.example%2Fmcp&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&state=s-1';
const described = { clientId: 'c-1', clientName: 'Claude', redirectHost: 'claude.ai', scopes: ['resumes:read', 'resumes:write'], resource: 'https://app.example/mcp' };
const problem = (status: number, code: string) => new Response(JSON.stringify({ type: 'about:blank', title: 'x', status, code, traceId: 't' }), { status, headers: { 'Content-Type': 'application/problem+json' } });

type Call = { method: string; url: string; body: unknown; headers: Headers };
let calls: Call[] = [];

function stub(routes: { session?: unknown; consent?: () => Response; decide?: () => Response }) {
  calls = [];
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    const method = init?.method ?? 'GET';
    calls.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : null, headers: new Headers(init?.headers) });
    if (url.includes('/api/v1/session')) return new Response(JSON.stringify(routes.session ?? signedIn), { status: 200, headers: { 'Set-Cookie': 'XSRF-TOKEN=t' } });
    if (url.includes('/api/v1/oauth/consent') && method === 'GET') return routes.consent?.() ?? new Response(JSON.stringify(described), { status: 200 });
    if (url.includes('/api/v1/oauth/consent') && method === 'POST') return routes.decide?.() ?? new Response(null, { status: 204 });
    return new Response('{}', { status: 404 });
  }));
}

function Where() { const location = useLocation(); return <output data-testid="where">{location.pathname + location.search}</output>; }

function renderAt(search = query) {
  return render(<MemoryRouter initialEntries={[`/oauth/consent?${search}`]}><SessionProvider><Routes>
    <Route path="/oauth/consent" element={<ConsentPage />} />
    <Route path="/login" element={<Where />} />
  </Routes></SessionProvider></MemoryRouter>);
}

beforeEach(() => { vi.mocked(navigateTo).mockReset(); document.cookie = 'XSRF-TOKEN=t'; });
afterEach(() => vi.unstubAllGlobals());

describe('MCP-01 consent page', () => {
  it('FC-01 shows the client, the unverified name, the redirect host, the scopes and the notice', async () => {
    stub({});
    renderAt();
    expect(await screen.findByRole('heading', { level: 1, name: /connect claude/i })).toBeVisible();
    expect(screen.getByText(/not verified/i)).toBeVisible();
    expect(screen.getByText(/claude\.ai/)).toBeVisible();
    expect(screen.getByText(/read your resumes/i)).toBeVisible();
    expect(screen.getByText(/create and change your resumes/i)).toBeVisible();
    expect(screen.getByText('Your resume content will be shared with Claude and the AI service it uses.')).toBeVisible();
    const describe = calls.find(c => c.url.includes('/api/v1/oauth/consent'))!;
    const sent = new URL(describe.url, 'http://localhost').searchParams;
    expect([sent.get('client_id'), sent.get('redirect_uri'), sent.get('scope'), sent.get('code_challenge'), sent.get('code_challenge_method'), sent.get('resource')])
      .toEqual(['c-1', 'https://claude.ai/api/mcp/auth_callback', 'resumes:read resumes:write', 'E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM', 'S256', 'https://app.example/mcp']);
  });

  it('FC-02 approve records the decision and then continues the authorization request', async () => {
    stub({});
    renderAt();
    fireEvent.click(await screen.findByRole('button', { name: /approve/i }));
    await waitFor(() => expect(navigateTo).toHaveBeenCalledWith(`/oauth/authorize?${query}`));
    const post = calls.find(c => c.method === 'POST')!;
    expect(post.body).toEqual({ clientId: 'c-1', redirectUri: 'https://claude.ai/api/mcp/auth_callback', scope: 'resumes:read resumes:write', resource: 'https://app.example/mcp', codeChallenge: 'E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM', decision: 'approve' });
    expect(post.headers.get('X-XSRF-TOKEN')).toBeTruthy();
  });

  it('FC-03 deny records the decision and continues the same way', async () => {
    stub({});
    renderAt();
    fireEvent.click(await screen.findByRole('button', { name: /deny/i }));
    await waitFor(() => expect(navigateTo).toHaveBeenCalledWith(`/oauth/authorize?${query}`));
    expect((calls.find(c => c.method === 'POST')!.body as { decision: string }).decision).toBe('deny');
  });

  it('FC-04 signed out goes to login and comes back', async () => {
    stub({ session: { authenticated: false, user: null } });
    renderAt();
    expect(await screen.findByTestId('where')).toHaveTextContent(`/login?returnTo=${encodeURIComponent(`/oauth/consent?${query}`)}`);
  });

  it('FC-04 an invalid request shows an error and no buttons', async () => {
    stub({ consent: () => problem(400, 'oauth_request_invalid') });
    renderAt();
    expect(await screen.findByRole('alert')).toHaveTextContent(/not valid/i);
    expect(screen.queryByRole('button', { name: /approve/i })).not.toBeInTheDocument();
  });

  it('FC-04 an unverified address is told to verify first and nothing navigates', async () => {
    stub({ decide: () => problem(403, 'email_not_verified') });
    renderAt();
    fireEvent.click(await screen.findByRole('button', { name: /approve/i }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/verify your email/i);
    expect(navigateTo).not.toHaveBeenCalled();
  });
});
