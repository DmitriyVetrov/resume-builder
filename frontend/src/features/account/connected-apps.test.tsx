import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConnectedApps } from './ConnectedApps';

const app = (id: string, clientName: string, redirectHost: string) => ({ id, clientName, redirectHost, scopes: ['resumes:read', 'resumes:write'], connectedAt: '2026-11-21T10:00:00Z' });
type Call = { method: string; url: string };
let calls: Call[] = [];

function stub(items: unknown[], revoke: () => Response = () => new Response(null, { status: 204 })) {
  calls = [];
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    const method = init?.method ?? 'GET';
    calls.push({ method, url });
    if (url.includes('/api/v1/session')) return new Response(JSON.stringify({ authenticated: true, user: null }), { status: 200, headers: { 'Set-Cookie': 'XSRF-TOKEN=t' } });
    if (method === 'GET') return new Response(JSON.stringify({ items }), { status: 200 });
    return revoke();
  }));
}

const show = () => render(<MemoryRouter><ConnectedApps /></MemoryRouter>);
afterEach(() => vi.unstubAllGlobals());

describe('MCP-01 connected apps', () => {
  it('FA-01 lists apps with name, host, scopes and date', async () => {
    stub([app('a1', 'Claude', 'claude.ai'), app('a2', 'Claude Code', '127.0.0.1')]);
    show();
    expect(await screen.findByRole('heading', { name: /connected apps/i })).toBeVisible();
    const rows = await screen.findAllByRole('listitem');
    expect(rows).toHaveLength(2);
    expect(within(rows[0]!).getByText('Claude')).toBeVisible();
    expect(within(rows[0]!).getByText(/claude\.ai/)).toBeVisible();
    expect(within(rows[0]!).getByText(/read and change/i)).toBeVisible();
    expect(within(rows[0]!).getByText(/21 Nov 2026/)).toBeVisible();
  });

  it('FA-01 shows an empty state', async () => {
    stub([]);
    show();
    expect(await screen.findByText(/no apps are connected/i)).toBeVisible();
  });

  it('FA-02 disconnect asks first, revokes, removes the row and announces it', async () => {
    stub([app('a1', 'Claude', 'claude.ai')]);
    show();
    fireEvent.click(await screen.findByRole('button', { name: /disconnect claude/i }));
    const dialog = await screen.findByRole('dialog');
    expect(calls.some(c => c.method === 'DELETE')).toBe(false);
    fireEvent.click(within(dialog).getByRole('button', { name: /^disconnect$/i }));
    await waitFor(() => expect(calls.some(c => c.method === 'DELETE' && c.url.endsWith('/api/v1/account/connected-apps/a1'))).toBe(true));
    expect(await screen.findByRole('status')).toHaveTextContent('Claude was disconnected.');
    expect(screen.queryByRole('listitem')).not.toBeInTheDocument();
  });

  it('FA-03 a failed revoke keeps the row and shows an error', async () => {
    stub([app('a1', 'Claude', 'claude.ai')], () => new Response(JSON.stringify({ type: 'about:blank', title: 'x', status: 500, code: 'internal_error', traceId: 't' }), { status: 500, headers: { 'Content-Type': 'application/problem+json' } }));
    show();
    fireEvent.click(await screen.findByRole('button', { name: /disconnect claude/i }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: /^disconnect$/i }));
    expect(await screen.findByRole('alert')).toBeVisible();
    expect(screen.getAllByRole('listitem')).toHaveLength(1);
  });
});
