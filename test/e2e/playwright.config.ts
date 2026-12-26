// End-to-end tests against a running compose stack (README.md).
import { defineConfig, devices } from '@playwright/test';
import { APP } from './lib/env.ts';

export default defineConfig({
  testDir: './specs',
  outputDir: './test-results/artifacts',
  fullyParallel: true,
  forbidOnly: !!process.env['CI'],
  retries: 0,
  timeout: 90_000,
  expect: { timeout: 15_000 },
  reporter: [['list'], ['html', { open: 'never', outputFolder: './playwright-report' }]],
  use: {
    ...devices['Desktop Chrome'],
    baseURL: APP,
    headless: true,
    // A system Chrome instead of Playwright's Chromium, when CHROME points at one.
    ...(process.env['CHROME'] ? { launchOptions: { executablePath: process.env['CHROME'] } } : {}),
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
  },
});
