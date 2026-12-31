import { defineConfig } from '@playwright/test';

// The tests need a running installation with the demo data. Tests.Aspire starts it and sets the variables.
export default defineConfig({
  testDir: 'e2e',
  workers: 1,
  forbidOnly: Boolean(process.env.CI),
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: 'line',
  use: { baseURL: process.env.PORTAL_URL, locale: 'en-US', timezoneId: 'America/New_York', trace: 'off', screenshot: 'only-on-failure' },
});
