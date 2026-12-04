import { expect, test, type Page } from '../test';
import { readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

// P15 LD01 (AC-P15-09, DD-P15-13): A06's NFR-02 measurement (P11/P14), with 20 samples each, while k6 holds 100
// users on the rehearsal stack. Cold: cache disabled and thumbnails cleared before every library load.
const ROOT = resolve(import.meta.dirname, '../../..');
const evidence = process.env.RESUMISER_QA_EVIDENCE;
const PASSWORD = 'correct-horse-battery-9';
const EMAIL = `qa-load-${Date.now()}@example.invalid`;
const FAST = 10 * 1000 * 1000 / 8; // 10 Mbit/s in bytes per second (NFR-02).
const SAMPLES = 20;

const fixture = (name: string, templateId = 'T1') => ({ ...JSON.parse(readFileSync(resolve(ROOT, `tests/fixtures/resumes/${name}.json`), 'utf8')), templateId });
const csrf = async (page: Page) => (await page.context().cookies()).find(cookie => cookie.name.endsWith('XSRF-TOKEN'))?.value ?? '';
const p95 = (values: number[]) => [...values].sort((a, b) => a - b)[Math.ceil(values.length * 0.95) - 1] as number;
const allVisibleThumbnailsPainted = () => {
  const cards = Array.from(document.querySelectorAll('.page-thumb')).filter(card => { const box = card.getBoundingClientRect(); return box.top < innerHeight && box.bottom > 0; });
  return cards.length > 0 && cards.every(card => card.querySelector('[data-page-sheet]'));
};

async function create(page: Page, document: Record<string, unknown>): Promise<{ id: string }> {
  const response = await page.request.post('/api/v1/resumes', { data: { source: 'document', document, copyPhotoFromResumeId: null }, headers: { 'Idempotency-Key': crypto.randomUUID(), 'X-XSRF-TOKEN': await csrf(page) } });
  expect(response.status(), await response.text()).toBe(201);
  return response.json();
}

test('LD01 NFR-02 at 10 Mbit/s under 100 concurrent editors: library and editor p95 ≤ 2 s over 20 cold loads each', async ({ page }) => {
  test.setTimeout(480_000);
  await page.goto('/sign-up');
  await page.getByRole('textbox', { name: /email/i }).fill(EMAIL);
  await page.getByLabel(/^password/i).first().fill(PASSWORD);
  await page.getByRole('button', { name: /sign up|create account/i }).click();
  await page.waitForURL(/verify|login|resumes|account/);
  await page.goto('/login');
  await page.getByRole('textbox', { name: /email/i }).fill(EMAIL);
  await page.getByLabel(/^password/i).first().fill(PASSWORD);
  await page.getByRole('button', { name: /log in|sign in/i }).click();
  await page.waitForURL(/\/resumes/);
  for (let index = 0; index < 12; index++) await create(page, fixture('one-page', ['T1', 'T2', 'T3'][index % 3]));
  const { id } = await create(page, fixture('four-pages'));

  await page.setViewportSize({ width: 1280, height: 900 });
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Network.enable');
  await cdp.send('Network.setCacheDisabled', { cacheDisabled: true });
  await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 20, downloadThroughput: FAST, uploadThroughput: FAST });
  const clearThumbnails = () => page.evaluate(() => new Promise<void>(done => { const request = indexedDB.deleteDatabase('resumiser-thumbnails'); request.onsuccess = request.onerror = request.onblocked = () => done(); }));
  const library: number[] = [];
  const editor: number[] = [];
  for (let run = 0; run < SAMPLES; run++) {
    await clearThumbnails();
    let start = Date.now();
    await page.goto('/resumes');
    await page.waitForFunction(allVisibleThumbnailsPainted, undefined, { timeout: 30_000, polling: 25 });
    library.push(Date.now() - start);
    start = Date.now();
    await page.goto(`/resumes/${id}/edit`);
    await page.waitForFunction(() => document.querySelector('[data-page-sheet]') && document.querySelector('[aria-label="Full name"], input') !== null, undefined, { timeout: 30_000, polling: 25 });
    editor.push(Date.now() - start);
  }
  const result = { samples: SAMPLES, library: { runs: library, p95: p95(library) }, editor: { runs: editor, p95: p95(editor) } };
  console.log(`NFR-02 under load ${JSON.stringify(result)}`);
  if (evidence) writeFileSync(`${resolve(ROOT, evidence)}/nfr02-under-load.json`, JSON.stringify(result, null, 1));
  expect(result.library.p95).toBeLessThanOrEqual(2000);
  expect(result.editor.p95).toBeLessThanOrEqual(2000);
});
