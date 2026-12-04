import { defineConfig, devices } from '@playwright/test';

// Real browser, real API, Mongo and Azurite behind real-stack/proxy.mjs. Not part of the fixture suite.
// P14 (AC-P14-04, DD-P14-04): every engine; port 4180, because Firefox and WebKit refuse 4190 (a blocked port, DD-P14-17); docs/phases/P14/tests/real-stack.sh runs one engine and one spec file at a time.
export default defineConfig<{ anonymousSession: boolean }>({
  testDir: 'real-stack',
  testMatch: ['*.spec.ts'],
  retries: 0,
  workers: 1,
  reporter: 'list',
  outputDir: 'test-results',
  // P14: real-stack.sh serves the ingress over HTTPS with a throwaway self-signed certificate (DD-P14-17).
  // P14: the fixture suite's anonymous `getSession` default must not hide the real API's answer.
  use: { baseURL: process.env.RESUMISER_REAL_URL ?? 'http://localhost:4180', anonymousSession: false, ignoreHTTPSErrors: true },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
    { name: 'firefox', use: { ...devices['Desktop Firefox'] } },
    { name: 'webkit', use: { ...devices['Desktop Safari'] } },
    // P15 BR01 (AC-P15-15, DD-P15-17): the host's Google Chrome stable, run outside the image against the rehearsal stack.
    { name: 'chrome', use: { ...devices['Desktop Chrome'], channel: 'chrome' } },
  ],
});
