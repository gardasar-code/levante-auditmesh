import { expect, type Page } from '@playwright/test';

import { look, signIn, test, tokens } from './portal';

const at = '2027-01-02T10:00:00Z';
const commit = 'a'.repeat(40);
const diff = [
  '--- a/src/Orders/Query.cs', '+++ b/src/Orders/Query.cs', '@@ -10,4 +10,4 @@ public sealed class Query', '     public string Build(string name)', '     {',
  '-        return "select * from orders where name = \'" + name + "\'";', '+        return "select * from orders where name = @name";', '     }', '',
].join('\n');

/** The demo writes no repairs and asks for no approvals, so their answers are made here. Everything else comes from the API. */
async function answer(page: Page, path: RegExp, body: unknown) {
  await page.route(path, (route) => route.fulfill({ json: body }));
}

const patch = (changes: object) => ({
  id: '01900000-0000-7000-8000-000000000001', findingId: '01900000-0000-7000-8000-000000000002', repository: 'orders-web', commit, runId: '01900000-0000-7000-8000-000000000003', status: 'proposed', check: 'repaired',
  reason: null, contentHash: 'b'.repeat(64), destination: 'github:api.github.com/example/orders', branch: 'auditmesh/repair-1', url: null, requestedBy: 'operator', createdAt: at, expiresAt: '2027-01-09T10:00:00Z', approvedBy: null,
  approvedAt: null, withdrawnBy: null, canBeApproved: true, ...changes,
});

for (const [width, colorScheme] of [[1280, 'light'], [390, 'dark']] as const) {
  test(`what waits for a person is readable before the decision, at ${width}`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await page.emulateMedia({ colorScheme });
    await signIn(page, tokens.admin);
    await page.route(/\/workspaces\/demo\/overview/, async (route) => {
      const response = await route.fetch();
      const overview = (await response.json()) as { repositories: object };
      await route.fulfill({ response, json: { ...overview, repairsWaiting: 2, decisionsEnding: 1, endingBefore: at, repositories: { ...overview.repositories, incomplete: 1 } } });
    });
    await page.goto('/w/demo');
    await expect(page.getByRole('region', { name: 'Needs attention' }).getByRole('link', { name: '2 findings have a repair that waits for your approval' })).toBeVisible();
    await look(page, `attention-${width}`);
    await page.getByRole('link', { name: '1 decision ends within 7 days or has ended' }).click();
    await expect(page.getByText(/^The decision ends before/)).toBeVisible();
    await expect(page.getByText(/^There are no findings with these filters/)).toBeVisible();

    const first = patch({});
    await answer(page, /\/findings\/[^/]+\/patches$/, { problem: null, commit, destination: first.destination, items: [first, patch({ id: '01900000-0000-7000-8000-000000000004', check: 'notTested', canBeApproved: false, obstacle: 'notTested' })] });
    await answer(page, /\/patches\/[^/]+$/, { patch: first, summary: 'The name becomes a parameter.', diff });
    await page.goto('/w/demo/findings?status=all');
    await page.getByRole('table').getByRole('link').first().click();
    await expect(page.getByText(/no test has shown the problem/)).toBeVisible();
    await look(page, `repairs-${width}`);
    await page.getByRole('button', { name: 'Read and decide…' }).click();
    await expect(page.getByRole('region', { name: 'Changed lines' }).locator('ins')).toHaveCount(1);
    await look(page, `repair-${width}`);
    await page.keyboard.press('Escape');

    const request = {
      id: '01900000-0000-7000-8000-0000abcd1234', requester: 'editor', command: 'run.start', subject: 'demo', content: '{\n  "mode": "full"\n}', status: 'waiting', requestedAt: at, expiresAt: at, decidedBy: null, decidedAt: null, canDecide: true, reference: null, reason: null,
    };
    await answer(page, /\/api\/.*\/approvals\?/, { items: [request, { ...request, id: '01900000-0000-7000-8000-0000abcd5678', status: 'refused', decidedBy: 'anna', canDecide: false, reason: 'Ask for one repository, not for all of them.' }], nextCursor: null });
    await page.goto('/w/demo/approvals?show=all');
    await expect(page.getByText('Reason: Ask for one repository, not for all of them.')).toBeVisible();
    await look(page, `approvals-${width}`);
    await page.getByRole('button', { name: /^Refuse:/ }).click();
    await expect(page.getByRole('dialog', { name: 'Refuse this request?' })).toBeVisible();
    await look(page, `refuse-${width}`);
  });
}
