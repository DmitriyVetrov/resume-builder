import { defineConfig, devices } from '@playwright/test';

// P15 LD01 (AC-P15-09): the NFR-02 browser measurement, run by scripts/release/rehearse.sh while k6 loads the
// rehearsal stack. Chromium only: the 10 Mbit/s profile is CDP network emulation (DD-P14-03).
export default defineConfig<{ anonymousSession: boolean }>({
  testDir: 'load',
  testMatch: ['*.spec.ts'],
  retries: 0,
  workers: 1,
  reporter: 'list',
  outputDir: 'test-results',
  use: { baseURL: process.env.RESUMISER_REAL_URL ?? 'https://localhost:4443', anonymousSession: false, ignoreHTTPSErrors: true },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});
