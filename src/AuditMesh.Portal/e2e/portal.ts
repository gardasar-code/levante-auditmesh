import AxeBuilder from '@axe-core/playwright';
import { expect, test as base, type Page } from '@playwright/test';

function required(name: string): string {
  const value = process.env[name];
  if (!value) {
    throw new Error(`${name} is not set.`);
  }

  return value;
}

export const tokens = { admin: required('PORTAL_ADMIN_TOKEN'), viewer: required('PORTAL_VIEWER_TOKEN') };

/** Every test fails on an error in the console: hydration and the content security policy report there. */
export const test = base.extend<{ quiet: void }>({
  quiet: [
    async ({ page }, use) => {
      const errors: string[] = [];
      page.on('pageerror', (error) => errors.push(error.message));
      page.on('console', (message) => {
        // A refused request is a part of some tests. Its text has no other sign.
        if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
          errors.push(message.text());
        }
      });
      await use();
      expect(errors).toEqual([]);
    },
    { auto: true },
  ],
});

export async function signIn(page: Page, token: string) {
  await page.goto('/sign-in');
  await page.getByLabel('Access token').fill(token);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Workspaces' })).toBeVisible();
}

export async function look(page: Page, name: string) {
  // In the middle of a transition every colour is a mixture.
  await page.evaluate(() => Promise.race([
    Promise.allSettled(document.getAnimations().filter((item) => item.effect?.getComputedTiming().endTime !== Infinity).map((item) => item.finished)),
    // One that is held back never finishes.
    new Promise((resolve) => setTimeout(resolve, 3_000)),
  ]));
  const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).analyze();
  expect(violations.map((item) => `${item.id}: ${item.nodes.map((node) => node.target.join(' ')).join(', ')}`), name).toEqual([]);
  // Only tables, code and the picture may be wider than the screen, inside their own frames.
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), name).toBeLessThanOrEqual(0);
  if (process.env.PORTAL_SCREENSHOTS) {
    await page.screenshot({ path: `${process.env.PORTAL_SCREENSHOTS}/${name}.png`, fullPage: true });
  }
}
