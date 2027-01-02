import { expect } from '@playwright/test';

import { look, signIn, test, tokens } from './portal';

test.describe.configure({ mode: 'serial' });

const contractFinding = /null|optional/i;

test('an operator continues a blocked audit and stops it', async ({ page }) => {
  test.setTimeout(120_000);
  await signIn(page, tokens.admin);
  await page.goto('/w/demo/runs');
  await page.getByRole('button', { name: 'Start an audit' }).click();
  const dialog = page.getByRole('dialog');
  // This agent is a choice of the workspace, but the installation does not enable it.
  await dialog.getByLabel('Agent').selectOption({ label: 'codex — Not enabled' });
  await expect(dialog.getByRole('alert')).toContainText('The agent codex is not enabled');
  await expect(dialog.getByRole('button', { name: 'Start', exact: true })).toBeDisabled();
  await look(page, 'start-agent');
  // The API takes it: an agent can be switched off later, too. The same request sent twice is one audit.
  const runs = await page.evaluate(async () => {
    const key = crypto.randomUUID();
    const start = async () => {
      const response = await fetch('/api/v1/workspaces/demo/runs', {
        method: 'POST', headers: { 'content-type': 'application/json', 'idempotency-key': key }, body: JSON.stringify({ mode: 'full', repositories: ['orders-api', 'orders-web', 'orders-worker'], agent: { provider: 'codex', model: null } }),
      });
      return ((await response.json()) as { id: string }).id;
    };
    return [await start(), await start()];
  });
  expect(runs[1]).toBe(runs[0]);
  await page.goto(`/w/demo/runs/${runs[0]}`);

  await expect(page.getByRole('heading', { name: 'Audit', exact: true })).toBeVisible();
  const blocked = page.getByText('The audit needs an operator.');
  await expect(blocked).toBeVisible({ timeout: 60_000 });
  await expect(page.getByText("The provider 'codex' is not enabled in this installation.").first()).toBeVisible();
  await look(page, 'blocked');
  await page.goto('/w/demo');
  await page.getByRole('link', { name: '1 audit needs an operator' }).click();
  await page.getByRole('table').getByRole('link').first().click();

  await page.getByRole('tab', { name: 'Steps' }).click();
  await page.getByLabel('Status').selectOption('blocked');
  await page.getByRole('button', { name: /^Show attempts:/ }).first().click();
  await expect(page.getByRole('dialog').getByRole('heading')).toContainText('Attempts');
  await expect(page.getByRole('status', { name: 'Loading…' })).toHaveCount(0);
  await look(page, 'attempts');
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);

  // Nothing has changed in the installation, so the audit comes back to the same state.
  const resumed = page.waitForResponse((response) => response.url().endsWith('/resume'));
  await page.getByRole('button', { name: 'Continue' }).click();
  expect((await resumed).ok()).toBe(true);
  await expect(blocked).toBeVisible({ timeout: 60_000 });

  await page.getByRole('button', { name: 'Stop the audit' }).focus();
  await page.keyboard.press('Enter');
  await page.getByRole('dialog').getByRole('button', { name: 'Stop', exact: true }).click();
  await expect(page.getByText('The audit was stopped. The results are not complete.')).toBeVisible({ timeout: 30_000 });
  await expect(page.getByRole('button', { name: 'Stop the audit' })).toHaveCount(0);

  // Two clicks have started one audit.
  await page.goto('/w/demo/runs?status=cancelled');
  await expect(page.getByRole('table').getByRole('link')).toHaveCount(1);
});

test('an operator starts an audit, follows it, reads the evidence and decides', async ({ page, context }) => {
  test.setTimeout(120_000);
  await page.goto('/sign-in');
  await look(page, 'sign-in');
  await signIn(page, tokens.admin);
  await look(page, 'workspaces');

  await page.getByRole('link', { name: /demo/ }).click();
  // The planned audit of the demonstration may be done already, so the number is not known here.
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible();
  await expect(page.getByText(/Repositories whose last audit checked everything planned: \d of 3\./)).toBeVisible();
  await page.getByRole('navigation').getByRole('link', { name: 'Audits' }).click();
  await page.getByRole('button', { name: 'Start an audit' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('checkbox', { name: 'orders-api' })).toBeChecked();
  await look(page, 'start');
  await dialog.getByRole('button', { name: 'Start', exact: true }).click();

  await expect(page.getByRole('heading', { name: 'Audit', exact: true })).toBeVisible();
  const status = page.getByRole('status').filter({ hasText: /audit|Everything planned/ });
  await expect(status).toContainText(/audit waits|audit is running/);
  await expect(status).toContainText(/finished, but not everything|Everything planned was checked/, { timeout: 90_000 });
  await expect(page.getByText(/^Independent check/)).toBeVisible();
  await look(page, 'run');

  for (const tab of ['Statements', 'Steps', 'Coverage', 'Links', 'Usage']) {
    await page.getByRole('tab', { name: tab }).click();
    await expect(page.getByRole('tabpanel', { name: tab }).getByRole('heading').first()).toBeVisible();
    await expect(page.getByRole('status', { name: 'Loading…' })).toHaveCount(0);
    await look(page, tab.toLowerCase());
  }

  // The demonstration keeps what the agent was asked and what it answered. Only an administrator gets here.
  await page.getByRole('button', { name: /^Show the question and the answer/ }).first().click();
  await expect(page.getByRole('region', { name: 'Answer of the agent' })).toContainText('schemaVersion');
  await page.getByText('What was sent: code and documents').click();
  await look(page, 'exchange');
  await page.getByRole('dialog').getByRole('button', { name: 'Close' }).click();

  // The stopped audit of the first test is an earlier one.
  await page.getByRole('tab', { name: 'Comparison' }).click();
  // The planned audit of the demonstration can be in the list too, before or after it.
  const earlier = page.getByLabel('Earlier audit', { exact: true });
  await earlier.selectOption(await earlier.locator('option', { hasText: 'Stopped' }).first().getAttribute('value'));
  await expect(page.getByRole('region', { name: 'Both audits' }).first()).toBeVisible();
  await look(page, 'comparison');
  const comparison = page.waitForEvent('download');
  await page.getByRole('link', { name: 'Download Markdown' }).click();
  expect((await comparison).suggestedFilename()).toMatch(/^comparison-.*\.md$/);

  const report = page.waitForEvent('download');
  await page.getByRole('tab', { name: 'Overview' }).click();
  await page.getByRole('link', { name: 'Download Markdown' }).click();
  expect((await report).suggestedFilename()).toMatch(/\.md$/);

  await page.getByRole('navigation').getByRole('link', { name: 'Findings' }).click();
  await expect(page.getByRole('table')).toBeVisible();
  await look(page, 'findings');
  await page.getByLabel('Order').selectOption('severity');
  await expect(page).toHaveURL(/sort=severity/);
  await page.getByRole('button', { name: 'Save this filter' }).click();
  await page.getByRole('dialog').getByRole('textbox', { name: 'Name' }).fill('Severe first');
  await look(page, 'filter-save');
  await page.keyboard.press('Enter');
  await page.reload();
  await expect(page.getByLabel('Saved filters')).toHaveValue('Severe first');
  await page.getByRole('searchbox').fill('no such title');
  await page.keyboard.press('Enter');
  // The field starts again when the address changes, so the next text has to wait for the answer.
  await expect(page.getByText('There are no findings with these filters.')).toBeVisible();
  await expect(page.getByRole('table')).toHaveCount(0);
  await page.getByRole('searchbox').fill('');
  await page.keyboard.press('Enter');
  await expect(page.getByRole('table')).toBeVisible();
  await page.getByRole('link', { name: contractFinding }).first().click();

  // Both ends of the contract, each with its commit and lines.
  const places = page.getByRole('article');
  await expect(places).toHaveCount(2);
  await expect(places.filter({ hasText: 'orders-api' })).toContainText(/[0-9a-f]{40}/);
  await expect(places.filter({ hasText: 'orders-web' })).toContainText(/[0-9a-f]{40}/);
  await look(page, 'finding');

  // The texts are read before anything is sent, and the issue is found from the finding.
  const findingPage = page.url();
  await page.getByRole('button', { name: 'Make a plan for demo-tracker' }).click();
  await expect(page.getByRole('heading', { name: 'Plan of issues' })).toBeVisible();
  await expect(page.getByRole('article')).toContainText('auditmesh-finding');
  await look(page, 'publication');
  await page.getByRole('button', { name: 'Approve…' }).click();
  await look(page, 'publication-approve');
  await page.getByRole('dialog').getByRole('button', { name: 'Send', exact: true }).click();
  await expect(page.getByRole('table').getByText('Sent', { exact: true })).toBeVisible({ timeout: 30_000 });
  await page.getByRole('navigation').getByRole('link', { name: 'Publications' }).click();
  await expect(page.getByRole('region', { name: 'Plans' }).getByText('Approved', { exact: true }).first()).toBeVisible();
  await look(page, 'publications');
  await page.goto(findingPage);
  await expect(page.getByRole('link', { name: /^fake:demo-tracker, number / })).toBeVisible();

  await page.getByRole('button', { name: 'Save the decision' }).click();
  await expect(page.getByText('Enter a reason.')).toBeVisible();
  await page.getByRole('radio', { name: 'Accept the risk' }).check();
  await page.getByLabel('Reason').fill('The synthetic consumer is replaced next month.');
  await page.getByRole('button', { name: 'Save the decision' }).click();
  await expect(page.getByText('The synthetic consumer is replaced next month.')).toBeVisible();
  await page.reload();
  await expect(page.getByText('Risk accepted').first()).toBeVisible();
  await expect(page.getByText('by local-admin', { exact: true })).toBeVisible();

  // A repair is written and shown. No test has run, so nobody can publish it.
  await page.getByRole('navigation').getByRole('link', { name: 'Findings' }).click();
  await page.getByRole('searchbox').fill('reliability.stale-response');
  await page.keyboard.press('Enter');
  await page.getByRole('table').getByRole('row').nth(1).getByRole('link').first().click();
  await page.getByRole('button', { name: 'Ask for a repair' }).click();
  const repair = page.getByRole('region', { name: 'Repair' }).getByRole('article');
  await expect(repair.getByText('Ready to read')).toBeVisible({ timeout: 60_000 });
  await look(page, 'repair');
  await repair.getByRole('button', { name: 'Show the change' }).click();
  await expect(page.getByRole('region', { name: 'Changed lines' })).toContainText('const current = ++this.last;');
  await expect(page.getByRole('dialog').getByRole('button', { name: 'Allow and publish' })).toHaveCount(0);
  await look(page, 'repair-change');
  await page.keyboard.press('Escape');
  await repair.getByRole('link', { name: 'Open the run' }).click();
  await expect(page.getByRole('heading', { name: /Repair|Audit/ }).first()).toBeVisible();
  await expect(page.getByRole('status', { name: 'Loading…' })).toHaveCount(0);
  await look(page, 'repair-run');

  // The credential is nowhere a script could take it.
  const seen = await page.evaluate(() => JSON.stringify([document.cookie, { ...localStorage }, { ...sessionStorage }, document.documentElement.outerHTML]));
  expect(seen).not.toContain(tokens.admin);
  const cookie = (await context.cookies()).find((item) => item.name === 'auditmesh-session');
  expect(cookie).toMatchObject({ httpOnly: true, sameSite: 'Strict' });
  expect(cookie?.value).not.toContain(tokens.admin);
});

test('the numbers of the overview are the lengths of the lists', async ({ page }) => {
  test.setTimeout(120_000);
  await signIn(page, tokens.viewer);
  const main = page.getByRole('main');
  // An audit of the schedule can run or start at any moment and change a number between the two pages. Then everything is compared again.
  await expect(async () => {
    await page.goto('/w/demo');
    await expect(main.getByRole('link', { name: /^Medium: / })).toBeVisible();
    await expect(main.getByRole('link', { name: /^(Queued|Running): / })).toHaveCount(0, { timeout: 100 });
    const links = await main.getByRole('link', { name: /: \d+$/ }).evaluateAll((items) => items.map((item) => ({ name: item.getAttribute('aria-label')!, href: item.getAttribute('href')! })));
    expect(links.length).toBeGreaterThan(8);
    for (const { name, href } of links) {
      const expected = Number(name.split(': ')[1]);
      await page.goto(href);
      await expect(page.getByRole('status', { name: 'Loading…' })).toHaveCount(0);
      await expect(page.getByRole('table').getByRole('link'), name).toHaveCount(expected);
    }
  }).toPass({ timeout: 100_000 });

  await page.goto('/w/demo/repositories');
  await page.getByRole('link', { name: 'Show the links of orders-api' }).click();
  await page.getByLabel('Direction').selectOption('provider');
  await page.getByRole('button', { name: /^Show .*orders-web$/ }).first().focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog');
  // A comparison of the descriptions names further commits below.
  for (const side of ['Consumer', 'Provider']) {
    await expect(dialog.getByRole('region', { name: side, exact: true }).getByText(/^[0-9a-f]{40}$/)).toHaveCount(1);
  }

  await expect(dialog.getByText(/orders\.ts:\d+/).first()).toBeVisible();
  await look(page, 'link');
  await page.keyboard.press('Escape');
  await page.getByLabel('Changed repository').selectOption('orders-api');
  await expect(page.getByRole('region', { name: 'What a change can reach' }).last()).toContainText('orders-web');
});

test('a viewer reads everything and changes nothing', async ({ page }) => {
  await signIn(page, tokens.viewer);
  await page.goto('/w/demo/runs');
  await expect(page.getByRole('table')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Start an audit' })).toHaveCount(0);

  await page.goto('/w/demo/findings?status=all');
  await page.getByRole('link', { name: contractFinding }).first().click();
  await expect(page.getByRole('article')).toHaveCount(2);
  await expect(page.getByRole('heading', { name: 'Decision' })).toHaveCount(0);

  // The hidden button is a courtesy. The API refuses.
  const status = await page.evaluate(async () => {
    const response = await fetch('/api/v1/workspaces/demo/runs', {
      method: 'POST',
      headers: { 'content-type': 'application/json', 'idempotency-key': 'viewer' },
      body: JSON.stringify({ mode: 'full', repositories: ['orders-api'] }),
    });
    return response.status;
  });
  expect(status).toBe(403);
});

test('an administrator keeps a schedule and looks after the system', async ({ page }) => {
  test.setTimeout(90_000);
  await signIn(page, tokens.admin);
  await page.goto('/w/demo/schedules');
  await page.getByRole('button', { name: 'Create a schedule' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('textbox', { name: 'Name' }).fill('weekly-api');
  await dialog.getByLabel('When').selectOption('weekly');
  await dialog.getByLabel('Day').selectOption('FRI');
  await dialog.getByLabel('Time', { exact: true }).fill('02:30');
  await dialog.getByRole('combobox', { name: 'Time zone' }).fill('Europe/Madrid');
  await page.getByRole('option', { name: 'Europe/Madrid' }).click();
  await dialog.getByLabel('What').selectOption('chosen');
  await dialog.getByRole('checkbox', { name: 'orders-api' }).check();
  await expect(dialog.getByRole('listitem')).toHaveCount(5);
  await expect(dialog.getByRole('listitem').first()).toContainText(/02:30.*GMT\+[12]/);
  await expect(dialog.getByRole('listitem').first()).toContainText('Your time');
  await look(page, 'schedule-new');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog).toHaveCount(0);

  const row = page.getByRole('row', { name: /weekly-api/ });
  await expect(row).toContainText('Friday at 02:30');
  await row.getByRole('button', { name: 'Pause weekly-api' }).click();
  await expect(row).toContainText('Paused');
  await page.reload();
  await expect(row).toContainText('Paused');
  await look(page, 'schedules-admin');
  await row.getByRole('button', { name: 'Change weekly-api' }).click();
  await dialog.getByLabel('When').selectOption('custom');
  await dialog.getByLabel('Quartz expression').fill('0 * * * * ?');
  await expect(dialog.getByRole('alert')).toContainText('at least 15 minutes');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog.getByLabel('Quartz expression')).toBeFocused();
  await expect(dialog).toBeVisible();
  await look(page, 'schedule-refused');
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await row.getByRole('button', { name: 'Delete weekly-api' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click();
  await expect(row).toHaveCount(0);

  await page.getByRole('navigation').getByRole('link', { name: 'System' }).click();
  await expect(page.getByRole('region', { name: 'fake' })).toContainText('Works');
  for (const [tab, text] of [['Agents', 'Calls today'], ['Settings', 'Limits of one audit'], ['Messages', 'Messages to other systems'], ['Results of tools', 'static analysis tools'], ['External sources', 'schema-catalog'], ['State', 'Active schedules'], ['Commands', 'schedule.delete'], ['Access', 'local-viewer']] as const) {
    await page.getByRole('tab', { name: tab }).click();
    await expect(page.getByRole('tabpanel', { name: tab }).getByText(text).first()).toBeVisible();
    await look(page, `system-${tab.toLowerCase().replaceAll(' ', '-')}`);
  }

  await page.getByRole('tab', { name: 'External sources' }).click();
  const server = page.getByRole('region', { name: 'schema-catalog', exact: true });
  await server.getByRole('button', { name: 'Check schema-catalog' }).click();
  await expect(server.getByRole('row', { name: /get_schema/ })).toContainText('Approved');
  await look(page, 'system-offered');
  await server.getByRole('button', { name: 'Stop schema-catalog' }).click();
  await look(page, 'system-stop');
  await page.getByRole('dialog').getByRole('button', { name: 'Stop', exact: true }).click();
  await expect(server.getByText('Stopped')).toBeVisible();
  await server.getByRole('button', { name: 'Allow again schema-catalog' }).click();
  await expect(server.getByText('Allowed')).toBeVisible();
});

test('files need a session with the right workspace', async ({ page, request }) => {
  await signIn(page, tokens.viewer);
  const { finding, run } = await page.evaluate(async () => {
    const items = async (path: string) => ((await (await fetch(`/api/v1/workspaces/demo/${path}`)).json()) as { items: { id: string; status: string; repair?: string | null }[] }).items;
    // A run that only writes a repair has no report.
    return { finding: (await items('findings'))[0]!.id, run: (await items('runs')).find((item) => !item.repair && ['partial', 'succeeded'].includes(item.status))!.id };
  });
  const files = [`findings/${finding}/evidence`, `runs/${run}/report?format=json`];
  for (const file of files) {
    const status = (workspace: string) => page.evaluate(async (path) => (await fetch(path)).status, `/api/v1/workspaces/${workspace}/${file}`);
    expect(await status('demo'), file).toBe(200);
    expect(await status('other'), file).toBe(404);
    // This client has no cookie of the page.
    expect((await request.get(`/api/v1/workspaces/demo/${file}`)).status(), file).toBe(401);
  }
});

test('errors are said as they are', async ({ page, request }) => {
  await page.goto('/w/demo/runs');
  await expect(page).toHaveURL(/\/sign-in/);
  await page.getByLabel('Access token').fill('wrong');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByText('The token is not accepted.')).toBeVisible();
  // The link that was opened first still leads to its page.
  await page.getByLabel('Access token').fill(tokens.viewer);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/w\/demo\/runs$/);

  await signIn(page, tokens.viewer);
  await page.goto('/w/demo/runs/01900000-0000-7000-8000-000000000000');
  await expect(page.getByText('There is no such object, or you have no access to it.')).toBeVisible();
  await page.goto('/w/other/findings');
  await expect(page.getByText('There is no such object, or you have no access to it.').first()).toBeVisible();

  await page.goto('/w/demo/nothing');
  await expect(page.getByRole('heading', { level: 1, name: 'There is no such page' })).toBeVisible();
  await expect(page.getByRole('navigation', { name: 'Sections' })).toBeVisible();
  await page.goto('/nothing');
  await expect(page.getByRole('heading', { level: 1, name: 'There is no such page' })).toBeVisible();

  const foreign = await request.post('/api/v1/workspaces/demo/runs', { headers: { origin: 'https://foreign.invalid', 'sec-fetch-site': 'cross-site' }, data: {} });
  expect(foreign.status()).toBe(403);
});

test('the keyboard is always seen', async ({ page }) => {
  await signIn(page, tokens.viewer);
  await page.goto('/w/demo/runs');
  await page.getByRole('table').getByRole('link').first().click();
  await expect(page.getByRole('main')).toBeFocused();
  await expect(page.getByRole('tab', { selected: true })).toBeVisible();
  // Everything in the order of the page, from the skip link to the tabs and what follows them.
  await page.evaluate(() => (document.activeElement as HTMLElement).blur());
  const hidden: string[] = [];
  for (let step = 0; step < 30; step++) {
    await page.keyboard.press('Tab');
    const unseen = await page.evaluate(() => {
      const item = document.activeElement as HTMLElement;
      // A field shows it with its line.
      const seen = item === document.body || item.matches('input, select, textarea') || (getComputedStyle(item).outlineStyle !== 'none' && getComputedStyle(item).outlineWidth !== '0px');
      return seen ? null : item.outerHTML.slice(0, 120);
    });
    if (unseen) {
      hidden.push(unseen);
    }
  }
  expect(hidden).toEqual([]);
});

test('every screen fits, in both themes and languages', async ({ page }) => {
  test.setTimeout(240_000);
  await signIn(page, tokens.viewer);
  await page.goto('/w/demo/findings?status=all');
  const finding = await page.getByRole('link', { name: contractFinding }).first().getAttribute('href');
  await page.goto('/w/demo/runs');
  const run = await page.getByRole('table').getByRole('link').first().getAttribute('href');
  const screens = { approvals: '/w/demo/approvals', schedules: '/w/demo/schedules', system: '/w/demo/system', overview: '/w/demo', trends: '/w/demo/trends', repositories: '/w/demo/repositories', runs: '/w/demo/runs', run: `${run}`, statements: `${run}?tab=statements`, work: `${run}?tab=work`, coverage: `${run}?tab=coverage`, graph: `${run}?tab=graph`, usage: `${run}?tab=usage`, compare: `${run}?tab=compare`, findings: '/w/demo/findings?status=all', finding: `${finding}` };

  // On a phone the sections are behind a button.
  await page.setViewportSize({ width: 320, height: 900 });
  await page.getByRole('button', { name: 'Sections' }).click();
  await look(page, 'sections-320');
  await page.getByRole('dialog', { name: 'Sections' }).getByRole('link', { name: 'Findings' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Findings' })).toBeVisible();
  await expect(page.getByRole('dialog')).toHaveCount(0);

  for (const [width, colorScheme] of [[320, 'light'], [390, 'dark'], [768, 'light'], [1024, 'dark'], [1366, 'dark'], [1920, 'light']] as const) {
    await page.setViewportSize({ width, height: 900 });
    await page.emulateMedia({ colorScheme });
    for (const [name, path] of Object.entries(screens)) {
      await page.goto(path);
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await expect(page.getByRole('status', { name: 'Loading…' })).toHaveCount(0);
      await look(page, `${name}-${width}-${colorScheme}`);
    }
  }

  await page.getByLabel('Language').selectOption('ru');
  await expect(page.getByRole('heading', { name: 'Доказательства' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'ru');
  await look(page, 'finding-ru');
});
