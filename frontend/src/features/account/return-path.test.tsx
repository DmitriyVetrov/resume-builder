import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { App } from '../../app/App';

const user = { id: '00000000-0000-4000-8000-000000000001', email: 'person-a@example.invalid', emailVerified: true, createdAt: '2026-11-03T12:00:00Z' };
afterEach(() => { vi.unstubAllGlobals(); window.history.replaceState({}, '', '/'); });

async function logInWith(returnTo: string) {
  let signedIn = false;
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    if (url.includes('/api/v1/auth/login') && init?.method === 'POST') { signedIn = true; return new Response(JSON.stringify({ authenticated: true, user }), { status: 200 }); }
    if (url.includes('/api/v1/session')) return new Response(JSON.stringify(signedIn ? { authenticated: true, user } : { authenticated: false, user: null }), { status: 200, headers: { 'Set-Cookie': 'XSRF-TOKEN=t' } });
    return new Response(JSON.stringify({ items: [], nextCursor: null }), { status: 200 });
  }));
  window.history.replaceState({}, '', `/login?returnTo=${encodeURIComponent(returnTo)}`);
  render(<App />);
  fireEvent.change(await screen.findByLabelText(/email/i), { target: { value: user.email } });
  fireEvent.change(screen.getByLabelText(/^password/i), { target: { value: 'valid-password-123' } });
  fireEvent.click(screen.getByRole('button', { name: /log in/i }));
}

it('FL-01 returns to the consent page with its whole query', async () => {
  const consent = '/oauth/consent?client_id=c-1&redirect_uri=https%3A%2F%2Fclaude.ai%2Fcb&state=s';
  await logInWith(consent);
  await waitFor(() => expect(window.location.pathname + window.location.search).toBe(consent));
});

it.each(['https://evil.example/oauth/consent?x=1', '//evil.example/oauth/consent', '/oauth/authorize?client_id=c'])('FL-01 still rejects %s', async returnTo => {
  await logInWith(returnTo);
  await waitFor(() => expect(window.location.pathname).toBe('/resumes'));
});
