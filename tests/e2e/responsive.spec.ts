// P14 AC-P14-06 (FR-EDT-07, NFR-05 "phone usable"): every screen at four widths, and the editor's functions on a phone.
import { readFileSync } from 'node:fs';
import { expect, test, type Page } from './test';
import { byName, noHorizontalOverflow, openScreen, SCREENS } from './screens';

const WIDTHS = [390, 768, 1024, 1280];

/** Below 1024 px every visible button in `main` is at least 44 px high (DD-UI-16). */
async function targetsAtLeast(page: Page, min: number) {
  const small = await page.getByRole('main').locator('button:visible, [role="button"]:visible, [role="tab"]:visible').evaluateAll((items, floor) => items
    .map(item => ({ name: item.getAttribute('aria-label') ?? item.textContent?.trim().slice(0, 40) ?? '', height: Math.round(item.getBoundingClientRect().height) }))
    .filter(item => item.height > 0 && item.height < floor), min);
  expect(small, `targets under ${min} px`).toEqual([]);
}

for (const screen of SCREENS) {
  test(`RV01 ${screen.name}: no horizontal scroll, navigation reachable, targets at 390, 768, 1024 and 1280 px`, async ({ page }) => {
    test.setTimeout(60_000);
    for (const width of WIDTHS) {
      await page.setViewportSize({ width, height: 900 });
      await openScreen(page, screen);
      await noHorizontalOverflow(page);
      const nav = page.getByRole('navigation', { name: 'Primary' });
      await expect(nav.getByRole('link', { name: 'Resumes' })).toBeVisible();
      await expect(nav.getByRole('link', { name: 'Account' })).toBeVisible();
      if (width < 1024) await targetsAtLeast(page, 44);
      // Leave the screen first: a request still in flight (a thumbnail's getResume) must not outlive its mocks.
      await page.goto('about:blank');
      await page.unrouteAll({ behavior: 'ignoreErrors' });
    }
  });
}

for (const width of [390, 768]) {
  test(`RV02 editor at ${width} px: the four tabs switch, and every top-bar function is reachable and works`, async ({ page }) => {
    await page.setViewportSize({ width, height: 844 });
    await openScreen(page, byName('editor'));
    for (const name of ['Sections', 'Edit', 'Preview', 'Design']) {
      const tab = page.getByRole('tab', { name });
      await tab.click();
      await expect(tab).toHaveAttribute('aria-selected', 'true');
      await expect(page.getByRole('tabpanel', { name })).toBeVisible();
      await noHorizontalOverflow(page);
    }
    const title = page.getByRole('textbox', { name: 'Resume title' });
    await title.fill('Phone title');
    await expect(page.getByTestId('save-status')).toHaveText(/Saved/, { timeout: 10_000 });
    await page.getByRole('button', { name: 'Undo' }).click();
    await expect(title).toHaveValue('Synthetic resume');
    await page.getByRole('button', { name: 'Redo' }).click();
    await expect(title).toHaveValue('Phone title');
    const [pdf] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /^Export PDF/ }).click()]);
    expect(pdf.suggestedFilename()).toMatch(/\.pdf$/);
    expect(readFileSync(await pdf.path()).subarray(0, 5).toString('latin1')).toBe('%PDF-');
    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /^Export TXT/ }).click()]);
    expect(download.suggestedFilename()).toMatch(/\.txt$/);
    await noHorizontalOverflow(page);
  });
}

test('RV03 editor at 1280 px: section panel, editing panel and preview side by side (FR-EDT-01)', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await openScreen(page, byName('editor'));
  await expect(page.getByRole('tablist', { name: 'Editor panels' })).toBeHidden();
  const boxes = [];
  for (const name of ['Sections', 'Edit', 'Preview']) {
    const region = page.getByRole('region', { name });
    await expect(region).toBeVisible();
    boxes.push((await region.boundingBox())!);
  }
  expect(boxes[0]!.x + boxes[0]!.width).toBeLessThanOrEqual(boxes[1]!.x + 1);
  expect(boxes[1]!.x + boxes[1]!.width).toBeLessThanOrEqual(boxes[2]!.x + 1);
});

test('RV04 the overflow check fails on a planted 2000 px element (harness negative)', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await openScreen(page, byName('landing'));
  await page.evaluate(() => { const wide = document.createElement('div'); wide.style.width = '2000px'; wide.style.height = '1px'; document.body.append(wide); });
  await expect(noHorizontalOverflow(page)).rejects.toThrow(/scrolls horizontally/);
  await page.evaluate(() => { const tiny = document.createElement('button'); tiny.textContent = 'x'; tiny.style.height = '20px'; document.querySelector('main')!.append(tiny); });
  await expect(targetsAtLeast(page, 44)).rejects.toThrow(/targets under 44/);
});
