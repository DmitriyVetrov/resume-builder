// P14 AC-P14-07 and AC-P14-08 (NFR-06, WCAG 2.1 AA): axe over every screen and dialog, a keyboard sweep of every screen,
// and the accessibility tree a screen reader reads from the editor.
import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Locator, type Page } from './test';
import { PNG } from './editor-fixture';
import { byName, openScreen, SCREENS, setTheme } from './screens';

const TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'];

async function axe(page: Page, label: string) {
  const { violations } = await new AxeBuilder({ page }).withTags(TAGS).analyze();
  expect(violations.map(v => `${label}: ${v.id} (${v.nodes.length}) ${v.nodes.slice(0, 3).map(n => n.target.join(' ')).join(' | ')}`)).toEqual([]);
}

for (const screen of SCREENS) {
  test(`AX01 ${screen.name}: axe clean in light and dark at 1280 and 390 px`, async ({ page, browserName }) => {
    test.skip(browserName !== 'chromium', 'The full matrix runs in Chromium; AX03 covers the main screens in Firefox and WebKit (DD-P14-07 scope).');
    test.setTimeout(90_000);
    for (const theme of ['light', 'dark'] as const) {
      for (const width of [1280, 390]) {
        await setTheme(page, theme);
        await page.setViewportSize({ width, height: 900 });
        await openScreen(page, screen);
        await axe(page, `${screen.name} ${theme} ${width}`);
        await page.unrouteAll({ behavior: 'ignoreErrors' });
      }
    }
  });
}

async function dialogRoundTrip(page: Page, opener: Locator, dialogName: RegExp, label: string) {
  await opener.focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: dialogName }).or(page.getByRole('menu', { name: dialogName }));
  await expect(dialog).toBeVisible();
  await axe(page, label);
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(opener, `${label}: focus returns to the opener`).toBeFocused();
}

test('AX02 dialogs and menus: axe clean in light and dark at 1280 and 390 px, Escape returns focus to the opener', async ({ page, browserName }) => {
  test.skip(browserName !== 'chromium', 'Dialog matrix in Chromium; the same components are axe-checked in Firefox and WebKit by their own phase specs.');
  test.setTimeout(300_000);
  for (const width of [1280, 390]) {
    for (const theme of ['light', 'dark'] as const) {
      const at = `${theme} ${width}`;
      await setTheme(page, theme);
      await page.setViewportSize({ width, height: 900 });
      await openScreen(page, byName('library'));
      await dialogRoundTrip(page, page.getByRole('button', { name: 'Create new resume' }), /create/i, `library create ${at}`);
      await dialogRoundTrip(page, page.getByRole('button', { name: /^Delete Synthetic resume/ }), /delete/i, `library delete ${at}`);
      await dialogRoundTrip(page, page.getByRole('button', { name: 'Theme' }), /theme/i, `theme menu ${at}`);
      await page.unrouteAll({ behavior: 'ignoreErrors' });
      await openScreen(page, byName('account'));
      await dialogRoundTrip(page, page.getByRole('button', { name: 'Change password' }), /re-authenticate to change password/i, `account password ${at}`);
      await dialogRoundTrip(page, page.getByRole('button', { name: /download your data/i }), /re-authenticate to download your data/i, `account data export ${at}`);
      await dialogRoundTrip(page, page.getByRole('button', { name: 'Delete account' }), /delete account/i, `account delete ${at}`);
      await page.unrouteAll({ behavior: 'ignoreErrors' });
      await openScreen(page, byName('editor'));
      await dialogRoundTrip(page, page.getByRole('button', { name: 'Version history' }), /version history/i, `editor history ${at}`);
      // The photo dialogs: the crop opens from an upload (no opener to return to), the removal from its button.
      if (width < 1024) await page.getByRole('tab', { name: 'Edit' }).click();
      await page.getByLabel('Upload photo').setInputFiles({ name: 'me.png', mimeType: 'image/png', buffer: PNG });
      const crop = page.getByRole('dialog', { name: /crop/i });
      await expect(crop).toBeVisible();
      await axe(page, `editor photo crop ${at}`);
      await crop.getByRole('button', { name: 'Save crop' }).click();
      await expect(crop).toBeHidden();
      await dialogRoundTrip(page, page.getByRole('button', { name: 'Remove photo' }), /remove/i, `editor photo removal ${at}`);
      await page.unrouteAll({ behavior: 'ignoreErrors' });
    }
  }
});

for (const name of ['library', 'editor', 'account']) {
  test(`AX03 ${name}: axe clean in light and dark at 1280 px in every engine`, async ({ page }) => {
    test.setTimeout(90_000);
    for (const theme of ['light', 'dark'] as const) {
      await setTheme(page, theme);
      await page.setViewportSize({ width: 1280, height: 900 });
      await openScreen(page, byName(name));
      await axe(page, `${name} ${theme}`);
      await page.unrouteAll({ behavior: 'ignoreErrors' });
    }
  });
}

test('AX04 a planted unnamed button is reported by the same helper (harness negative)', async ({ page }) => {
  await openScreen(page, byName('landing'));
  await page.evaluate(() => { document.querySelector('main')!.append(document.createElement('button')); });
  await expect(axe(page, 'planted')).rejects.toThrow(/button-name/);
});

/** Tab through the page: every enabled visible control gets focus once with a visible indicator, and focus never sticks. */
async function keyboardSweep(page: Page, label: string) {
  const reachable = await page.evaluate(() => {
    const selector = 'a[href], button, input, select, textarea, [tabindex], [contenteditable="true"]';
    // `checkVisibility` also sees the content of a closed <details>, which keeps a layout box under `content-visibility: hidden`.
    const visible = (el: Element) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && el.checkVisibility({ visibilityProperty: true, contentVisibilityAuto: true }) && !el.closest('[inert],[aria-hidden="true"]'); };
    const seenRadio = new Set<string>();
    let n = 0;
    const out: string[] = [];
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(selector))) {
      if ((el as HTMLButtonElement).disabled || el.tabIndex < 0 || !visible(el)) continue;
      if (el instanceof HTMLInputElement && el.type === 'radio') { if (seenRadio.has(el.name)) continue; seenRadio.add(el.name); }
      el.dataset.kbSweep = String(n++);
      out.push(el.dataset.kbSweep);
    }
    return out;
  });
  const visited = new Set<string>();
  const unindicated: string[] = [];
  let previous = -1;
  // Start at the top of the document, whatever the page focused on load: a sentinel before every control.
  await page.evaluate(() => { const start = document.createElement('span'); start.tabIndex = 0; start.dataset.kbStart = ''; document.body.prepend(start); start.focus(); });
  for (let i = 0; i < reachable.length * 2 + 10 && visited.size < reachable.length; i++) {
    await page.keyboard.press('Tab');
    const now = await page.evaluate(() => {
      const el = document.activeElement as HTMLElement | null;
      // Past the last control focus leaves the document (Firefox keeps `activeElement` on that control): that is the wrap, not a trap.
      if (!el || el === document.body || !document.hasFocus() || 'kbStart' in el.dataset) return null;
      const w = window as unknown as { kbSeen?: number };
      el.dataset.kbSeen ??= String((w.kbSeen = (w.kbSeen ?? 0) + 1));
      // A visually hidden native input (a segment, a swatch, the upload) shows its ring on the label that wraps it.
      const ring = (node: Element | null) => { if (!node) return false; const s = getComputedStyle(node); return (s.outlineStyle !== 'none' && parseFloat(s.outlineWidth) > 0) || (s.boxShadow !== 'none' && s.boxShadow !== ''); };
      const indicated = ring(el) || (el instanceof HTMLInputElement && (ring(el.closest('label')) || [...(el.labels ?? [])].some(ring)));
      const radioGroup = el instanceof HTMLInputElement && el.type === 'radio' ? el.name : null;
      const sweep = el.dataset.kbSweep ?? (radioGroup ? document.querySelector<HTMLElement>(`input[type=radio][name="${radioGroup}"][data-kb-sweep]`)?.dataset.kbSweep : undefined) ?? el.closest<HTMLElement>('[data-kb-sweep]')?.dataset.kbSweep ?? null;
      return { id: Number(el.dataset.kbSeen), sweep, indicated, name: el.getAttribute('aria-label') ?? (el.textContent?.trim().slice(0, 30) || (el instanceof HTMLInputElement ? `input ${el.type} ${el.labels?.[0]?.textContent?.trim().slice(0, 30) ?? el.id}` : el.tagName)) };
    });
    if (!now) continue;
    // Focus that does not move ends the sweep: at the end of the page (Firefox keeps focus on the last control) or at a
    // trap; a trap leaves controls after it unreached, which the check below reports.
    if (now.id === previous) break;
    previous = now.id;
    if (now.sweep !== null) visited.add(now.sweep);
    if (!now.indicated) unindicated.push(now.name);
  }
  const missed = await page.evaluate(ids => ids.map(id => document.querySelector<HTMLElement>(`[data-kb-sweep="${id}"]`)).filter(Boolean).map(el => el!.getAttribute('aria-label') ?? el!.textContent?.trim().slice(0, 30) ?? el!.tagName), reachable.filter(id => !visited.has(id)));
  expect(missed, `${label}: controls Tab never reached`).toEqual([]);
  expect([...new Set(unindicated)], `${label}: focus without a visible indicator`).toEqual([]);
}

for (const screen of SCREENS) {
  test(`KB01 ${screen.name}: Tab reaches every control with a visible focus indicator and no trap`, async ({ page }) => {
    test.setTimeout(120_000);
    await page.setViewportSize({ width: 1280, height: 900 });
    await openScreen(page, screen);
    await keyboardSweep(page, screen.name);
  });
}

test('KB03 the sweep reports a planted trap and a control without a focus indicator (harness negative)', async ({ page }) => {
  await openScreen(page, byName('landing'));
  await page.evaluate(() => {
    const main = document.querySelector('main')!;
    const plain = document.createElement('button'); plain.textContent = 'No ring'; plain.style.outline = 'none'; plain.style.boxShadow = 'none'; plain.className = 'kb-plain';
    main.append(plain);
  });
  await expect(keyboardSweep(page, 'planted ring')).rejects.toThrow(/focus without a visible indicator/);
  await page.evaluate(() => {
    document.querySelector('.kb-plain')!.remove();
    const main = document.querySelector('main')!;
    const trap = document.createElement('button'); trap.textContent = 'Trap';
    trap.addEventListener('keydown', event => { if (event.key === 'Tab') event.preventDefault(); });
    const after = document.createElement('button'); after.textContent = 'After the trap';
    main.prepend(trap); main.append(after);
  });
  await expect(keyboardSweep(page, 'planted trap')).rejects.toThrow(/controls Tab never reached/);
});

test('KB02 editor: a section moves and a slider changes from the keyboard, and the preview follows', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await openScreen(page, byName('editor'));
  const order = () => page.locator('[data-section-row]').evaluateAll(nodes => nodes.map(node => node.getAttribute('data-section-row')));
  const before = await order();
  // Move buttons belong to the selected row: select it from the keyboard first.
  await page.getByRole('list', { name: 'Resume sections' }).getByRole('button', { name: /^Experience/ }).focus();
  await page.keyboard.press('Enter');
  await page.getByRole('button', { name: 'Move up Experience' }).focus();
  await page.keyboard.press('Enter');
  await expect.poll(order).not.toEqual(before);
  expect((await order())[0]).toBe(before[1]);
  await page.getByRole('tab', { name: 'Design' }).click();
  const slider = page.getByRole('slider', { name: 'Section spacing' });
  const value = Number(await slider.inputValue());
  await slider.focus();
  await page.keyboard.press('ArrowRight');
  await expect(slider).toHaveValue(String(value + 1));
  await expect(page.getByTestId('value-Section spacing')).toHaveText(String(value + 1));
});

test('AT01 the editor reads as named controls: top bar, section panel, entry form, rich text toolbar, preview controls', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await openScreen(page, byName('editor'));
  await expect(page.locator('.editor-topbar')).toMatchAriaSnapshot({ name: 'editor-topbar.aria.yml' });
  await expect(page.getByRole('region', { name: 'Sections' })).toMatchAriaSnapshot({ name: 'editor-sections.aria.yml' });
  await page.getByRole('list', { name: 'Resume sections' }).getByRole('button', { name: /^Experience/ }).click();
  await page.getByRole('button', { name: /^Edit entry 1: First job/ }).click();
  await expect(page.getByRole('region', { name: 'Edit' })).toMatchAriaSnapshot({ name: 'editor-entry-form.aria.yml' });
  await page.getByRole('list', { name: 'Resume sections' }).getByRole('button', { name: /^Summary/ }).click();
  await expect(page.getByRole('toolbar').first()).toMatchAriaSnapshot({ name: 'editor-rich-text-toolbar.aria.yml' });
  await expect(page.getByRole('region', { name: 'Preview' }).getByRole('group').or(page.getByRole('region', { name: 'Preview' }).getByRole('toolbar')).first()).toMatchAriaSnapshot({ name: 'editor-preview-controls.aria.yml' });
});

test('AT02 the editor announcer is a polite status region and announces going offline', async ({ page, context }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await openScreen(page, byName('editor'));
  const announcer = page.getByTestId('announcer');
  await expect(announcer).toHaveAttribute('role', 'status');
  await expect(announcer).toHaveAttribute('aria-live', 'polite');
  await context.setOffline(true);
  await page.getByRole('textbox', { name: 'Resume title' }).fill('Offline edit');
  await expect(announcer).toHaveText('Offline, changes kept locally', { timeout: 15_000 });
  await context.setOffline(false);
});

test('AT03 a conflict that cannot be saved as a copy is an alert', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  const api = await openScreen(page, byName('editor'));
  api.limitReached = true;
  api.writeElsewhere('Changed elsewhere');
  await page.getByRole('textbox', { name: 'Resume title' }).fill('My edit');
  await expect(page.getByRole('alert').filter({ hasText: 'This resume changed elsewhere' })).toBeVisible({ timeout: 15_000 });
});
