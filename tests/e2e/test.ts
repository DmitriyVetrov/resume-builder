// P14 (AC-P14-03, DD-P14-05): the suite's `test`. Every spec imports `test` and `expect` from here, so every /api/v1
// exchange in every browser context the test fixture creates is checked against the contract, and a violation fails
// the test that caused it.
import { test as base, expect } from '@playwright/test';
import type { BrowserContext, Request, Response } from '@playwright/test';
import { contractGuard } from './contract-guard';

export type GuardRecord = { violations: string[]; exchanges: number; unread: number; ignore: (pattern: RegExp) => void };

const API = /\/api\/v1\//;

export function watch(context: BrowserContext, record: GuardRecord, ignored: RegExp[]): () => Promise<void> {
  const guard = contractGuard();
  const pending: Promise<void>[] = [];
  const report = (items: string[]) => { for (const item of items) if (!ignored.some(pattern => pattern.test(item))) record.violations.push(item); };
  const onRequest = (request: Request) => {
    if (!API.test(new URL(request.url()).pathname)) return;
    record.exchanges++;
    // A multipart or binary body has no text form (`postData()` is null); the guard then checks its content type only.
    // Chromium hands over no bytes for a file part either, but a `multipart/` type carries a boundary only when the
    // browser serialised a form body, so that type is a body (DD-P14-19).
    const text = request.postData();
    const type = request.headers()['content-type'] ?? null;
    const body = text ?? (request.postDataBuffer()?.length || /^multipart\//i.test(type ?? '') ? 'binary' : null);
    report(guard.checkRequest(request.method(), request.url(), type, body));
  };
  const onResponse = (response: Response) => {
    const request = response.request();
    if (!API.test(new URL(request.url()).pathname)) return;
    pending.push((async () => {
      const type = (await response.headerValue('content-type')) ?? null;
      let body: string | null = null;
      // A content type on an empty answer (a 204 from `route.fulfill`) is no body; binary bodies are checked by type only.
      let bytes: Buffer;
      // An engine may not hand over a body (Chromium: an aborted unmocked 404, or an answer a navigation discarded);
      // the status and content type are still checked, so no engine skips the exchange.
      try { bytes = await response.body(); } catch { record.unread++; report(guard.checkStatus(request.method(), request.url(), response.status(), type)); return; }
      if (bytes.length) body = type && /json/.test(type) ? bytes.toString('utf8') : 'binary';
      const declared = bytes.length ? type : null;
      report(guard.checkResponse(request.method(), request.url(), response.status(), declared, body));
    })());
  };
  context.on('request', onRequest);
  context.on('response', onResponse);
  return async () => {
    context.off('request', onRequest);
    context.off('response', onResponse);
    await Promise.all(pending);
  };
}

/** The contract's `SessionAnonymous` example: the fixture suite's default `getSession` answer. */
const ANONYMOUS = JSON.stringify({ authenticated: false, user: null });

export const test = base.extend<{ contractGuard: GuardRecord; anonymousSession: boolean }>({
  // Every page asks `getSession` first. In the fixture suite a spec that mocks no session gets the contract's anonymous
  // answer instead of the preview server's empty 404; a page route still wins. The real-stack config turns it off.
  anonymousSession: [true, { option: true }],
  // Depends on `page` so that it is torn down before the page closes and every answer body can still be read.
  contractGuard: [async ({ context, page: _page, anonymousSession }, use, testInfo) => {
    if (anonymousSession) await context.route('**/api/v1/session', route => route.request().method() === 'GET'
      ? route.fulfill({ status: 200, contentType: 'application/json', headers: { 'Cache-Control': 'no-store' }, body: ANONYMOUS })
      : route.fallback());
    const ignored: RegExp[] = [];
    const record: GuardRecord = { violations: [], exchanges: 0, unread: 0, ignore: pattern => { ignored.push(pattern); } };
    const stop = watch(context, record, ignored);
    await use(record);
    await stop();
    if (record.violations.length) await testInfo.attach('contract-violations', { body: [...new Set(record.violations)].join('\n'), contentType: 'text/plain' });
    expect([...new Set(record.violations)], 'contract violations (AC-P14-03)').toEqual([]);
  }, { auto: true }],
});

export { expect };
export type { Page, Route, Locator, BrowserContext, TestInfo, Download, Request, Response } from '@playwright/test';
