// P14 AC-P14-09 (UI-UX-DESIGN P14 row, ADR-053, DD-P14-07): the main screens against committed baselines, Chromium only.
import { expect, test } from './test';
import { byName, openScreen, setTheme, VISUAL } from './screens';

for (const name of VISUAL) {
  test(`VI01 ${name} matches its baselines in light and dark at 1280 and 390 px`, async ({ page, browserName }) => {
    test.skip(browserName !== 'chromium', 'Firefox and WebKit rasterise text differently; they are covered by geometry (RV01) instead (DD-P14-07).');
    test.setTimeout(90_000);
    for (const theme of ['light', 'dark'] as const) {
      for (const width of [1280, 390]) {
        await setTheme(page, theme);
        await page.setViewportSize({ width, height: 900 });
        await openScreen(page, byName(name));
        await page.evaluate(() => document.fonts.ready);
        await expect(page).toHaveScreenshot(`${name}-${theme}-${width}.png`, { fullPage: true, animations: 'disabled', caret: 'hide', maxDiffPixelRatio: 0.005 });
        await page.unrouteAll({ behavior: 'ignoreErrors' });
      }
    }
  });
}
