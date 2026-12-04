// P14 AC-P14-05: the whole product in one user's life, through the UI, against the real API, Mongo, Azurite and Mailpit,
// in every engine (docs/phases/P14/tests/real-stack.sh).
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { inflateSync } from 'node:zlib';
import { expect, test, type Page } from '../test';
import { choose } from '../select';

const ROOT = resolve(import.meta.dirname, '../../..');
const MAILPIT = process.env.RESUMISER_MAILPIT_URL ?? 'http://127.0.0.1:8025';
const PASSWORD = 'correct-horse-battery-9';
const EMAIL = `qa-journey-${Date.now()}@example.invalid`;
// NFR-07: Ukrainian, Spanish and Slovak names, each with letters outside Latin-1.
const FULL_NAME = 'Олександра Ґудзь-Їжакевич';
const HEADLINE = 'Iñaki Núñez-Gómez · Ľubomír Šťastný';
test.setTimeout(600_000);

const edit = (page: Page) => page.getByRole('region', { name: 'Edit' });
const design = (page: Page) => page.getByRole('region', { name: 'Design' });
const preview = (page: Page) => page.getByRole('region', { name: 'Preview' });
const row = (page: Page, name: string) => page.getByRole('list', { name: 'Resume sections' }).getByRole('button', { name: new RegExp(`^${name}`) });
const saved = (page: Page) => expect(page.getByTestId('save-status')).toHaveText('Saved', { timeout: 15_000 });
const richText = (page: Page) => edit(page).getByRole('textbox', { name: 'Text', exact: true });

async function login(page: Page, password = PASSWORD) {
  await page.goto('/login');
  await page.getByRole('textbox', { name: /email/i }).fill(EMAIL);
  await page.getByLabel(/^password/i).first().fill(password);
  await page.getByRole('button', { name: /log in|sign in/i }).click();
}

/**
 * The pages of a PDF and their text: each page's content streams inflated, every hex glyph string mapped through the
 * ToUnicode CMap of the font selected by the last `Tf` (subset fonts reuse glyph codes, so one map per font), and a
 * line break at each text-positioning operator.
 */
function pdfFacts(bytes: Buffer): { pages: number; text: string } {
  const source = bytes.toString('latin1');
  const objects = new Map<string, { dict: string; data: string }>();
  for (const header of source.matchAll(/(\d+) 0 obj\b/g)) {
    const from = header.index! + header[0].length;
    const end = source.indexOf('endobj', from);
    const keyword = source.indexOf('stream', from);
    if (keyword < 0 || keyword > end) { objects.set(header[1]!, { dict: source.slice(from, end), data: '' }); continue; }
    const start = keyword + (source.startsWith('stream\r\n', keyword) ? 8 : 7);
    const raw = bytes.subarray(start, source.indexOf('endstream', start));
    let data: string;
    try { data = inflateSync(raw).toString('latin1'); } catch { data = raw.toString('latin1'); }
    objects.set(header[1]!, { dict: source.slice(from, keyword), data });
  }
  const object = (id: string | undefined) => { const found = id ? objects.get(id) : undefined; if (!found) throw new Error(`PDF object ${id} missing`); return found; };
  const ref = (text: string, key: string) => text.match(new RegExp(`/${key}\\s+(\\d+) 0 R`))?.[1];
  const refs = (text: string) => [...text.matchAll(/(\d+) 0 R/g)].map(([, id]) => id!);
  // A destination may hold several UTF-16 units with spaces between them (a ligature: `<0066 0069>`).
  const unicode = (hex: string) => String.fromCharCode(...(hex.replace(/\s+/g, '').match(/.{4}/g) ?? []).map(unit => parseInt(unit, 16)));
  const code = (n: number) => n.toString(16).toUpperCase().padStart(4, '0');
  const cmap = (id: string | undefined) => {
    const map = new Map<string, string>();
    const text = object(id).data;
    for (const [, block] of text.matchAll(/beginbfchar([\s\S]*?)endbfchar/g))
      for (const [, from, to] of block!.matchAll(/<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f\s]+)>/g)) map.set(from!.toUpperCase().padStart(4, '0'), unicode(to!));
    for (const [, block] of text.matchAll(/beginbfrange([\s\S]*?)endbfrange/g))
      for (const [, lo, hi, rest] of block!.matchAll(/<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(\[[^\]]*\]|<[0-9A-Fa-f]+>)/g)) {
        const first = parseInt(lo!, 16), last = parseInt(hi!, 16);
        if (rest!.startsWith('[')) [...rest!.matchAll(/<([0-9A-Fa-f\s]+)>/g)].forEach(([, to], i) => map.set(code(first + i), unicode(to!)));
        else for (let n = first, u = parseInt(rest!.slice(1, -1), 16); n <= last; n++, u++) map.set(code(n), String.fromCharCode(u));
      }
    return map;
  };
  const isPages = (dict: string) => /\/Type\s*\/Pages\b/.test(dict);
  const leaves = (id: string): string[] => { const dict = object(id).dict; return isPages(dict) ? refs(dict.match(/\/Kids\s*\[([^\]]*)\]/)![1]!).flatMap(leaves) : [id]; };
  const root = [...objects.entries()].find(([, entry]) => isPages(entry.dict) && !/\/Parent\b/.test(entry.dict));
  if (!root) throw new Error('PDF has no page tree');
  const pages = leaves(root[0]);
  const text = pages.map(id => {
    const page = object(id).dict;
    const resources = ref(page, 'Resources') ? object(ref(page, 'Resources')).dict : page;
    const fonts = new Map([...(resources.match(/\/Font\s*<<([^>]*)>>/)?.[1] ?? '').matchAll(/\/([^\s/]+)\s+(\d+) 0 R/g)]
      .map(([, name, font]) => [name!, cmap(ref(object(font).dict, 'ToUnicode'))] as const));
    const stream = refs(page.match(/\/Contents\s*(\[[^\]]*\]|\d+ 0 R)/)![1]!).map(part => object(part).data).join('\n');
    let font = new Map<string, string>();
    let out = '';
    for (const [, name, hex, move] of stream.matchAll(/\/([^\s/]+)\s+[\d.]+\s+Tf\b|<([0-9A-Fa-f]+)>|\b(Td|TD|Tm|T\*|ET)\b/g)) {
      if (move) out += '\n';
      else if (name) font = fonts.get(name) ?? new Map();
      else out += (hex!.match(/.{4}/g) ?? []).map(glyph => font.get(glyph.toUpperCase()) ?? '').join('');
    }
    return out;
  }).join('\n');
  return { pages: pages.length, text };
}

test('J01 sign-up to account deletion, through every main screen, with Unicode names (AC-P14-05)', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });

  // Sign up, and follow the mailed verification link (FR-ACC-01).
  await page.goto('/sign-up');
  await page.getByRole('textbox', { name: /email/i }).fill(EMAIL);
  await page.getByLabel(/^password/i).first().fill(PASSWORD);
  await page.getByRole('button', { name: /sign up|create account/i }).click();
  await page.waitForURL(/verify|login|resumes|account/);
  let token: string | undefined;
  await expect.poll(async () => {
    const list = await (await page.request.get(`${MAILPIT}/api/v1/search?query=${encodeURIComponent(`to:"${EMAIL}"`)}`)).json();
    const message = list.messages?.[0];
    if (!message) return false;
    const body = await (await page.request.get(`${MAILPIT}/api/v1/message/${message.ID}`)).json();
    token = /verify-email#t=([^\s"<]+)/.exec(`${body.Text}\n${body.HTML}`)?.[1];
    return !!token;
  }, { timeout: 120_000, intervals: [2000] }).toBe(true);
  await page.goto(`/verify-email#t=${token}`);
  await expect(page.getByText(/verified/i).first()).toBeVisible({ timeout: 15_000 });

  // A wrong password is refused; the right one opens the empty library (FR-ACC-02, FR-LIB-02).
  const refused = page.waitForResponse(response => response.url().endsWith('/api/v1/auth/login'));
  await login(page, 'wrong-password-123');
  const wrong = await refused;
  expect(wrong.status()).toBe(401);
  expect((await wrong.json()).code).toBe('invalid_credentials');
  await expect(page).toHaveURL(/\/login/);
  await login(page);
  await page.waitForURL(/\/resumes$/);
  await expect(page.getByRole('heading', { level: 2, name: 'No resumes yet' })).toBeVisible();

  // Create from scratch (FR-LIB-03) and fill the header (FR-HDR-01, NFR-07).
  await page.getByRole('button', { name: 'Create your first resume' }).click();
  const create = page.getByRole('dialog');
  if (await create.isVisible().catch(() => false)) await create.getByRole('button', { name: /start from scratch/i }).click();
  await page.waitForURL(/\/resumes\/[^/]+\/edit$/);
  const id = page.url().match(/resumes\/([^/]+)\/edit/)![1]!;
  await page.getByRole('textbox', { name: 'Resume title' }).fill('Journey CV');
  await page.getByRole('textbox', { name: 'Full name' }).fill(FULL_NAME);
  await page.getByRole('textbox', { name: 'Headline' }).fill(HEADLINE);
  await edit(page).getByRole('button', { name: 'Add contact' }).click();
  await page.keyboard.type('oleksandra@example.invalid');
  await edit(page).getByRole('button', { name: 'Add contact' }).click();
  await page.keyboard.type('+421 900 123 456');

  // One section of each type (FR-SEC-01, FR-TYP-01): text, entries, list, inline.
  await row(page, 'Professional Summary').click();
  await richText(page).click();
  await page.keyboard.type('Backend engineer in Košice and Kyiv.');
  await row(page, 'Professional Experience').click();
  await edit(page).getByRole('button', { name: 'Add entry' }).click();
  await page.keyboard.type('Senior engineer');
  await choose(edit(page).getByRole('combobox', { name: 'Start month' }), '3');
  await edit(page).getByRole('spinbutton', { name: 'Start year' }).fill('2021');
  await edit(page).getByRole('checkbox', { name: 'Present' }).check();
  await row(page, 'Skills').click();
  await edit(page).getByRole('button', { name: 'Add item' }).click();
  await page.keyboard.type('Go, PostgreSQL');
  await row(page, 'Languages').click();
  await richText(page).click();
  await page.keyboard.type('Українська, Español, Slovenčina');
  await saved(page);

  // A photo (FR-PHO-01).
  await row(page, 'Header').click();
  await page.getByLabel('Upload photo').setInputFiles(resolve(ROOT, 'tests/fixtures/resumes/photo-600.jpg'));
  const crop = page.getByRole('dialog', { name: /crop/i });
  await expect(crop).toBeVisible({ timeout: 15_000 });
  await crop.getByRole('button', { name: 'Save crop' }).click();
  await expect(crop).toBeHidden({ timeout: 15_000 });

  // Design (FR-TPL-01, FR-CLR-01, FR-LAY-*): every template, an accent, a font size; the preview follows (FR-PRV-01).
  await page.locator('#right-tab-Design').click();
  for (const template of ['Compact', 'Sidebar', 'Panel', 'Classic Timeline']) {
    await design(page).getByRole('radio', { name: template }).check();
    await expect(design(page).getByRole('radio', { name: template })).toBeChecked();
  }
  await design(page).getByRole('radiogroup', { name: 'Accent colour' }).getByRole('radio').nth(1).check();
  await design(page).getByRole('radio', { name: 'Large' }).check();
  await saved(page);
  await page.locator('#right-tab-Preview').click();
  const sheets = preview(page).locator('[data-page-sheet]');
  await expect(sheets.first()).toBeVisible({ timeout: 20_000 });
  await expect(preview(page).locator('[data-role="name"]').first()).toContainText(FULL_NAME.toUpperCase().slice(0, 5), { ignoreCase: true });
  const pageCount = await sheets.count();
  expect(pageCount).toBeGreaterThanOrEqual(1);

  // PDF and TXT (FR-PDF-01/02, FR-TXT-01): same pages as the preview, the typed names, UTF-8 without BOM.
  const [pdfDownload] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Export PDF', exact: true }).click()]);
  expect(pdfDownload.suggestedFilename()).toBe('Journey-CV.pdf');
  const pdf = pdfFacts(readFileSync(await pdfDownload.path()));
  expect(pdf.pages).toBe(pageCount);
  // Templates set the header in capitals (as the rendering fixtures do), so the names are compared without case;
  // every letter outside Latin-1 must still be there.
  for (const needle of ['Олександра', 'Ґудзь-Їжакевич', 'Iñaki', 'Núñez-Gómez', 'Ľubomír', 'Šťastný', 'Košice']) expect(pdf.text.toLocaleLowerCase(), needle).toContain(needle.toLocaleLowerCase());
  const [txtDownload] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Export TXT', exact: true }).click()]);
  const txt = readFileSync(await txtDownload.path());
  expect([...txt.subarray(0, 3)]).not.toEqual([0xef, 0xbb, 0xbf]);
  for (const needle of [FULL_NAME, HEADLINE, 'Українська, Español, Slovenčina', 'Senior engineer']) expect(txt.toString('utf8'), needle).toContain(needle);

  // The library: rename, copy, trash and restore (FR-LIB-02, 04, 05).
  await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Resumes' }).click();
  await expect(page.getByRole('article')).toHaveCount(1);
  await page.getByRole('button', { name: 'Rename Journey CV' }).click();
  await page.keyboard.press('ControlOrMeta+a');
  await page.keyboard.type('Journey CV 2026');
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { level: 2, name: 'Journey CV 2026' })).toBeVisible();
  await page.getByRole('button', { name: 'Copy Journey CV 2026' }).click();
  await expect(page.getByRole('article')).toHaveCount(2);
  await page.getByRole('button', { name: 'Delete Journey CV 2026', exact: true }).first().click();
  await page.getByRole('dialog').getByRole('button', { name: 'Move to trash' }).click();
  await expect(page.getByRole('article')).toHaveCount(1);
  await page.goto('/resumes/trash');
  await page.getByRole('button', { name: /^Restore Journey CV 2026/ }).click();
  await expect(page.getByText('Restored.')).toBeVisible();
  await page.goto('/resumes');
  await expect(page.getByRole('article')).toHaveCount(2);
  const stored = await (await page.request.get(`/api/v1/resumes/${id}`)).json();
  expect(stored.document.header.fullName).toBe(FULL_NAME);

  // The data archive (FR-ACC-04).
  await page.goto('/account');
  await page.getByRole('button', { name: /download your data/i }).click();
  await page.getByRole('dialog').getByLabel(/password/i).fill(PASSWORD);
  const archive = page.waitForEvent('download');
  await page.getByRole('dialog').getByRole('button', { name: /confirm/i }).click();
  expect((await archive).suggestedFilename()).toMatch(/^resumiser-data-\d{4}-\d{2}-\d{2}\.zip$/);
  await expect(page.getByRole('status').filter({ hasText: /downloaded resumiser-data-/i })).toBeVisible({ timeout: 60_000 });

  // Sign out and in again, then delete the account; its login is refused afterwards (FR-ACC-03).
  await page.getByRole('button', { name: 'Log out' }).click();
  // The library painted thumbnails, so this device holds the user's local data and log-out offers to remove it (T-ID-06).
  const local = page.getByRole('dialog', { name: 'Local data on this device' });
  await local.getByRole('button', { name: 'Remove and log out' }).click();
  await page.waitForURL(/\/login|\/$/);
  expect(await page.evaluate(() => Object.keys(localStorage).filter(key => key.startsWith('resumiser:last-section:')))).toEqual([]);
  await login(page);
  await page.waitForURL(/\/resumes$/);
  await page.goto('/account');
  await page.getByRole('button', { name: 'Delete account' }).click();
  const dialog = page.getByRole('dialog', { name: 'Delete account' });
  // Two steps (FR-ACC-03): the password is re-confirmed, then the deletion request is reviewed and sent.
  await dialog.getByRole('textbox', { name: 'Current password' }).fill(PASSWORD);
  await dialog.getByRole('button', { name: 'Confirm' }).click();
  await expect(dialog.getByText('Your password is confirmed.', { exact: false })).toBeVisible();
  await dialog.getByRole('button', { name: 'Delete account' }).click();
  await expect(dialog).toBeHidden({ timeout: 15_000 });
  const after = page.waitForResponse(response => response.url().endsWith('/api/v1/auth/login'));
  await login(page);
  expect((await after).status()).toBe(401);
  await expect(page).toHaveURL(/\/login/);
});
