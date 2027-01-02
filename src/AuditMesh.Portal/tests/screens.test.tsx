// @vitest-environment jsdom
import './navigation';

import { cleanup, act, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, expect, test, vi } from 'vitest';

import { FindingScreen } from '@/components/findings/FindingScreen';
import { FindingsScreen } from '@/components/findings/FindingsScreen';
import { OverviewScreen } from '@/components/overview/OverviewScreen';
import { RepositoriesScreen } from '@/components/overview/RepositoriesScreen';
import { RunScreen } from '@/components/runs/RunScreen';
import { RunsScreen } from '@/components/runs/RunsScreen';
import { NotFound } from '@/components/shell/NotFound';
import { Shell } from '@/components/shell/Shell';
import { SignInForm } from '@/components/shell/SignInForm';
import { WorkspacesScreen } from '@/components/shell/WorkspacesScreen';
import { leaveTo } from '@/lib/leave';

import * as data from './data';
import { address, router, show, stubApi, Wrapper, type Answer } from './render';

vi.mock('@/lib/leave', () => ({ leaveTo: vi.fn() }));

const w = '/api/v1/workspaces/shop';
const empty = { body: { items: [], nextCursor: null } };

beforeEach(() => {
  vi.clearAllMocks();
  address.path = '/w/shop/runs';
  address.query = '';
});

const runApi = (changes: Parameters<typeof data.details>[0] = {}, more: Record<string, Answer> = {}) => stubApi({
  [`GET ${w}/runs/run-1`]: { body: data.details(changes) },
  [`GET ${w}/runs/run-1/tasks`]: { body: { items: [{ id: '1', stage: 'analyze', key: 'a', status: 'failed', attempts: 3, availableAt: data.at, deferReason: null, error: 'x' }], nextCursor: null } },
  [`GET ${w}/runs/run-1/coverage`]: { body: data.coverage() },
  [`GET ${w}/runs/run-1/context`]: { body: [] },
  [`GET ${w}/runs/run-1/alerts`]: { body: [] },
  [`GET ${w}/runs/run-1/units`]: empty,
  ...more,
});
const runScreen = <RunScreen workspace="shop" run="run-1" />;

test('a partial run says that it is not complete, with the reason', async () => {
  runApi({ status: 'partial', statusReason: '2 units have no result.' });
  show(runScreen);

  expect(await screen.findByText(/not everything was checked/)).toBeInTheDocument();
  expect(screen.getByText('2 units have no result.')).toBeInTheDocument();
  expect(await screen.findByText(/1 failed/)).toBeInTheDocument();
  expect(await screen.findByText('Not checked yet')).toBeInTheDocument();
  expect(screen.getByText('The history was rewritten.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Stop the audit' })).not.toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Download JSON' })).toHaveAttribute('href', `${w}/runs/run-1/report?format=json`);
});

test('an audit of a proposed change says that findings stay as they are', async () => {
  runApi({ trigger: 'webhook', requestedBy: 'webhook/orders', proposal: 7 });
  show(runScreen);

  expect(await screen.findByText(/only at the files of a proposed change/)).toBeInTheDocument();
  expect(screen.getByText('webhook/orders, proposed change 7')).toBeInTheDocument();
});

test('stopping a run is asked for once more', async () => {
  const calls = runApi({ status: 'running' }, { [`POST ${w}/runs/run-1/cancel`]: { body: data.run({ status: 'running', cancelRequested: true }) } });
  const user = show(runScreen);

  await user.click(await screen.findByRole('button', { name: 'Stop the audit' }));
  expect(calls.some((call) => call.method === 'POST')).toBe(false);
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Stop' }));

  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.headers.get('idempotency-key')).toBeTruthy());
});

test('a stopped run names the person who stopped it', async () => {
  runApi({ status: 'cancelled', cancelRequested: true, cancelledBy: 'masha' });
  show(runScreen);
  expect(await screen.findByText('Stopped by')).toBeInTheDocument();
  expect(screen.getByText('masha')).toBeInTheDocument();
});

test('a blocked run is continued by an operator, and a refusal is shown', async () => {
  runApi({ status: 'blocked', statusReason: 'The provider is not signed in.' }, { [`POST ${w}/runs/run-1/resume`]: { status: 409, body: { title: 'x' } } });
  const user = show(runScreen, { role: 'operator' });

  await user.click(await screen.findByRole('button', { name: 'Continue' }));
  expect(await screen.findByText(/Somebody changed it in the meantime/)).toBeInTheDocument();
});

test('a reviewer sees no commands for runs', async () => {
  runApi({ status: 'blocked', cancelRequested: true });
  show(runScreen, { role: 'reviewer' });
  expect(await screen.findByText('The audit needs an operator.', { exact: false })).toBeInTheDocument();
  expect(screen.getByText('The audit stops after the current steps.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Continue' })).not.toBeInTheDocument();
});

test('a person finds out whether a file was checked', async () => {
  address.query = 'tab=coverage&file=Orders';
  const calls = runApi({}, { [`GET ${w}/runs/run-1/units`]: { body: { items: [{ key: 'orders-api/src', repository: 'orders-api', profile: 'correctness', status: 'checked', reason: null, matches: ['src/Orders.cs'] }], nextCursor: null } } });
  const user = show(runScreen);
  expect(await screen.findByRole('row', { name: 'Checked src/Orders.cs orders-api correctness' })).toBeInTheDocument();
  expect(calls.some((call) => call.path.includes('file=Orders'))).toBe(true);
  const field = screen.getByRole('searchbox', { name: 'A part of the path' });
  await user.clear(field);
  await user.type(field, ' Absent.cs {Enter}');
  expect(router.replace.mock.lastCall?.[0] ?? router.push.mock.lastCall?.[0]).toContain('file=Absent.cs');
});

test('a file without a result here leads to the audit that checked it', async () => {
  address.query = 'tab=coverage&file=Orders';
  const unit = { key: 'orders-api/src', repository: 'orders-api', profile: 'correctness', status: 'deferred', reason: null, matches: ['src/Orders.cs'] };
  runApi({}, { [`GET ${w}/runs/run-1/units`]: { body: { items: [{ ...unit, checkedBy: { runId: 'run-0', finishedAt: '2026-12-31T10:00:00Z' } }, { ...unit, key: 'orders-api/test' }], nextCursor: null } } });
  show(runScreen);
  expect(await screen.findByRole('link', { name: /The same content was checked by the audit of/ })).toHaveAttribute('href', '/w/shop/runs/run-0');
  expect(screen.getByText('No audit has checked it')).toBeInTheDocument();
});

test('a change that arrives only after an upgrade is listed and marked', async () => {
  address.query = 'tab=graph&changed=orders-api';
  runApi({}, { [`GET ${w}/runs/run-1/graph`]: { body: { links: [data.link()], cycles: [], impact: [{ repository: 'orders-web', distance: 1, afterUpgrade: false }, { repository: 'orders-worker', distance: 1, afterUpgrade: true }] } } });
  show(runScreen);
  expect(await screen.findByRole('row', { name: 'orders-worker Only after an upgrade: an older package is in use 1' })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: 'orders-web With the next build 1' })).toBeInTheDocument();
});

test('a file without a unit is explained', async () => {
  address.query = 'tab=coverage&file=absent';
  runApi({});
  show(runScreen);
  expect(await screen.findByText(/No unit of this audit has such a file/)).toBeInTheDocument();
});

test('gaps, units without a result and silent sources are listed', async () => {
  address.query = 'tab=coverage&units=deferred';
  runApi({}, {
    [`GET ${w}/runs/run-1/coverage`]: { body: { ...data.coverage({ deferred: 60 }), open: [{ status: 'deferred', reason: 'The limit is reached.', units: 60, example: 'orders-api/src' }] } },
    [`GET ${w}/runs/run-1/units`]: { body: { items: [{ key: 'orders-api/src', status: 'deferred', reason: 'The limit is reached.' }], nextCursor: 'more' } },
    [`GET ${w}/runs/run-1/context`]: { body: [{ server: 'schema', capability: 'get', arguments: { subject: 'orders' }, status: 'unavailable', reason: 'No answer in time.' }] },
    [`GET ${w}/runs/run-1/alerts`]: { body: [{ repository: 'orders-api', source: 'ci', tool: 'lint', toolVersion: '3', commit: 'a'.repeat(40), current: 12, matched: 5, stale: 7, outside: 0, duplicates: 0, reason: null }] },
  });
  show(runScreen);

  const reasons = await screen.findByRole('region', { name: 'Reasons' });
  expect(within(reasons).getByRole('row', { name: 'The limit is reached. Deferred 60 orders-api/src' })).toBeInTheDocument();
  expect(within(await screen.findByRole('region', { name: 'Deferred' })).getByText('orders-api/src')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Next page' })).toBeInTheDocument();
  expect(await screen.findByText('No parser for this language.')).toBeInTheDocument();
  expect(await screen.findByText('Unavailable')).toBeInTheDocument();
  expect(await screen.findByRole('row', { name: 'orders-api lint 3 ci aaaaaaaaaaaa 12 5 7 0' })).toBeInTheDocument();
});

test('an operator starts an audit of what is left', async () => {
  const left = { ...data.coverage({ deferred: 113 }), elsewhere: 100, profiles: [{ profile: 'security', units: { planned: 0, checked: 1, reused: 1, deferred: 113, failed: 0 } }] };
  const calls = runApi({ status: 'partial', results: { checked: 2, units: 115, findings: 2 } }, {
    [`GET ${w}/runs/run-1/coverage`]: { body: left }, [`GET ${w}`]: { body: data.workspace }, 'GET /api/v1/system/providers': { body: [] }, [`POST ${w}/runs`]: { body: data.run({ id: 'run-2' }) },
  });
  const user = show(runScreen);

  expect(await screen.findByText('Other audits checked 100 of them with the same content.')).toBeInTheDocument();
  expect(await screen.findByText('Security')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Check the rest' }));
  expect(await screen.findByText(/skips what was checked with the same content/)).toBeInTheDocument();
  expect(screen.getByRole('radio', { name: 'Changes only' })).toBeChecked();
  await user.click(screen.getByRole('button', { name: 'Start' }));
  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ mode: 'incremental', repositories: ['orders-api'] }));
});

test('nothing is left when other audits checked the rest', async () => {
  runApi({ status: 'partial', results: { checked: 2, units: 5, findings: 2 } }, { [`GET ${w}/runs/run-1/coverage`]: { body: { ...data.coverage({ deferred: 3 }), elsewhere: 3 } } });
  show(runScreen);
  expect(await screen.findByText('Other audits checked all of them with the same content.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Check the rest' })).not.toBeInTheDocument();
});

test('an audit without a call of an agent says so', async () => {
  const details = data.details({ mode: 'incremental', results: { checked: 4, units: 4, findings: 0 } });
  runApi({}, { [`GET ${w}/runs/run-1`]: { body: { ...details, budget: { ...details.budget, calls: 0 } } } });
  show(runScreen);
  expect(await screen.findByText(/No agent was called: nothing has changed/)).toBeInTheDocument();
});

test('a partial run says in numbers how much was checked and leads to the gaps and its findings', async () => {
  runApi({ status: 'partial', results: { checked: 2, units: 115, findings: 2 } }, { [`GET ${w}/runs/run-1/coverage`]: { body: { ...data.coverage(), candidates: { pending: 0, rejected: 0, confirmed: 2, refuted: 0, inconclusive: 1, gone: 0 } } } });
  show(runScreen);

  expect(await screen.findByText(/113 units of code were not checked/)).toBeInTheDocument();
  expect(screen.getByRole('progressbar', { name: 'Units of code checked' })).toHaveAttribute('aria-valuetext', '2 of 115');
  expect(screen.getByRole('link', { name: 'Show what was not checked and why' })).toHaveAttribute('href', '/w/shop/runs/run-1?tab=coverage');
  expect(screen.getByRole('link', { name: 'Show 2 findings of this audit' })).toHaveAttribute('href', '/w/shop/findings?status=all&run=run-1');
  expect(await screen.findByRole('link', { name: 'Undecided: 1, show the statements' })).toHaveAttribute('href', '/w/shop/runs/run-1?tab=statements&verdict=inconclusive');
  expect(screen.getByRole('link', { name: 'Audits' })).toHaveAttribute('href', '/w/shop/runs');
});

test('a blocked audit can end with what it has, but only when it has something', async () => {
  const calls = runApi({ status: 'blocked', results: { checked: 2, units: 115, findings: 0 } }, { [`POST ${w}/runs/run-1/finish`]: { body: { id: 'run-1', status: 'queued' } } });
  const user = show(runScreen);
  await user.click(await screen.findByRole('button', { name: 'Finish with what is there' }));
  await waitFor(() => expect(calls.some((call) => call.path.endsWith('/finish'))).toBe(true));
  cleanup();

  runApi({ status: 'blocked', results: { checked: 0, units: 115, findings: 0 } });
  show(runScreen);
  expect(await screen.findByRole('button', { name: 'Continue' })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Finish with what is there' })).not.toBeInTheDocument();
});

test.each([
  [{ reason: 'anotherRun', run: 'run-9', until: null }, /This one starts after it/, '/w/shop/runs/run-9'],
  [{ reason: 'anotherRun', run: null, until: null }, /This one starts after it/, null],
  [{ reason: 'worker', run: null, until: null }, /Every worker is busy/, null],
  [{ reason: 'time', run: null, until: data.at }, /goes on by itself not before/, null],
] as const)('a waiting audit says what it waits for: %o', async (waiting, text, href) => {
  const calls = runApi({ status: 'queued' }, { [`GET ${w}/runs/run-1`]: { body: { ...data.details({ status: 'queued' }), waiting } } });
  show(runScreen);
  expect(await screen.findByText(text)).toBeInTheDocument();
  const link = screen.queryByRole('link', { name: 'Show that audit' });
  expect(link?.getAttribute('href') ?? null).toBe(href);
  expect(screen.getByRole('progressbar', { name: 'Analysis' })).toHaveAttribute('aria-valuetext', '1 of 3, 1 failed');
  expect(calls.some((call) => call.path.includes('/tasks'))).toBe(false);
});

test('a running audit does not call the work that is left a gap', async () => {
  runApi({ status: 'running', results: { checked: 2, units: 115, findings: 0 } });
  show(runScreen);
  expect(await screen.findByText('2 of 115')).toBeInTheDocument();
  expect(screen.queryByText(/were not checked/)).not.toBeInTheDocument();
});

test('an undecided statement shows its reason, and its texts stay text', async () => {
  address.query = 'tab=statements&verdict=inconclusive';
  const statement = {
    id: 's-1', status: 'inconclusive', unit: 'orders-api/src', finding: 'finding-1', rule: 'correctness.other', title: 'The list `items` can be empty', severity: 'medium',
    rootCause: '<img src=x>', trigger: 't', impact: 'i', reason: 'The caller is [not shown](http://x).', missing: ['The code of the caller.'],
    places: [{ repository: 'orders-api', commit: 'a'.repeat(40), path: 'src/a.cs', symbol: null, startLine: 3, endLine: 5, sha256: 'b'.repeat(64) }],
    artifact: 'e'.repeat(64),
  };
  const calls = runApi({}, { [`GET ${w}/runs/run-1/statements`]: { body: { items: [statement], nextCursor: null } }, [`GET ${w}/runs/run-1/statements/s-1/evidence`]: { body: data.evidence } });
  const user = show(runScreen);

  const article = await screen.findByRole('article', { name: 'The list items can be empty' });
  expect(within(article).getByText('items').tagName).toBe('CODE');
  expect(within(article).getByText('The caller is [not shown](http://x).')).toBeInTheDocument();
  expect(within(article).getByText('The code of the caller.')).toBeInTheDocument();
  expect(within(article).getByText('orders-api: src/a.cs, lines 3–5')).toBeInTheDocument();
  expect(within(article).getAllByRole('link')).toHaveLength(1);
  expect(document.querySelector('img')).toBeNull();
  expect(calls.find((call) => call.path.includes('/statements'))!.path).toContain('status=inconclusive');
  // The code is read only for the statement somebody wants to decide.
  expect(calls.some((call) => call.path.endsWith('/evidence'))).toBe(false);
  await user.click(within(article).getByRole('button', { name: 'Show the code' }));
  expect(await within(article).findByText('first')).toBeInTheDocument();
  await user.click(within(article).getByRole('button', { name: 'Hide the code' }));
  expect(within(article).queryByText('first')).not.toBeInTheDocument();
  await user.selectOptions(screen.getByLabelText('Result of the check'), 'refuted');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?tab=statements&verdict=refuted', { scroll: false });
});

test('the list of audits tells them apart by what they checked and found', async () => {
  const results = { checked: 2, units: 115, findings: 0 };
  stubApi({ [`GET ${w}/runs`]: { body: { items: [data.run({ results }), data.run({ id: 'run-2', proposal: 7, results: { ...results, findings: null } }), data.run({ id: 'run-3', results: null })], nextCursor: null } } });
  show(<RunsScreen workspace="shop" />);
  const rows = within(await screen.findByRole('table')).getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell').slice(2, 4).map((cell) => cell.textContent));
  expect(rows).toEqual([['2 of 115', '0'], ['2 of 115', 'in the report'], ['', '']]);
});

test('the list of findings says what shows each of them', async () => {
  address.path = '/w/shop/findings';
  stubApi({ [`GET ${w}/findings`]: { body: { items: [data.finding({ reproduced: true }).finding, data.finding({ id: 'finding-2', reproduced: false }).finding, data.finding({ id: 'finding-3', places: [{ repository: 'orders-api', path: 'src/Dto.cs', line: 8 }, { repository: 'orders-web', path: 'src/card.ts', line: 4 }] }).finding], nextCursor: null } }, [`GET ${w}`]: { body: data.workspace } });
  show(<FindingsScreen workspace="shop" />);
  expect(await screen.findByText('src/Dto.cs:8 and 1 more')).toBeInTheDocument();
  const rows = within(await screen.findByRole('table')).getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell')[2]!.textContent);
  expect(rows).toEqual(['Yes, by a test', 'No, from reading the code', '']);
});

test('the findings of one audit are a filter that can be removed', async () => {
  address.path = '/w/shop/findings';
  address.query = 'status=all&run=run-1';
  const calls = stubApi({ [`GET ${w}/findings`]: empty, [`GET ${w}`]: { body: data.workspace } });
  const user = show(<FindingsScreen workspace="shop" />);
  expect(await screen.findByText('Confirmed by one audit')).toBeInTheDocument();
  expect(calls.find((call) => call.path.includes('/findings'))!.path).toContain('run=run-1');
  screen.getByText('Confirmed by one audit').parentElement!.focus();
  await user.keyboard('{Delete}');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings?status=all', { scroll: false });
});

test('waiting approvals are seen from every page, and the menu of a phone closes itself', async () => {
  const request = { id: 'a', canDecide: true };
  stubApi({ [`GET ${w}/approvals`]: { body: { items: [request, { ...request, id: 'b' }, { ...request, id: 'c', canDecide: false }], nextCursor: null } } });
  const user = show(<Shell caller={data.caller('operator')}>content</Shell>);
  expect(await screen.findByRole('link', { name: 'Approvals 2 waiting' })).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Sections', hidden: true }));
  const menu = await screen.findByRole('dialog', { name: 'Sections' });
  await user.click(within(menu).getByRole('link', { name: 'Findings' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
});

test('another page takes the keyboard to its content', () => {
  stubApi({ [`GET ${w}/approvals`]: empty });
  const page = (text: string) => <Shell caller={data.caller('viewer')}>{text}</Shell>;
  const { rerender } = render(page('one'), { wrapper: Wrapper });
  expect(screen.getByRole('main')).not.toHaveFocus();
  address.path = '/w/shop/findings';
  rerender(page('two'));
  expect(screen.getByRole('main')).toHaveFocus();
});

test('an address without a page says so and leads back', () => {
  show(<NotFound />);
  expect(screen.getByRole('heading', { level: 1, name: 'There is no such page' })).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'To the overview' })).toHaveAttribute('href', '/w/shop');
});

test('an object that does not exist has a heading and a way back, an existing one its own title', async () => {
  stubApi({});
  show(findingScreen);
  expect(await screen.findByText(/There is no such object/)).toBeInTheDocument();
  expect(screen.getByRole('heading', { level: 1, name: 'Finding' })).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Findings' })).toHaveAttribute('href', '/w/shop/findings');
  cleanup();

  findingApi({});
  show(findingScreen);
  const title = (await screen.findByRole('heading', { level: 1 })).textContent;
  expect(document.title).toBe(`${title} · Levante.AuditMesh`);
});

test('full coverage says it in words', async () => {
  address.query = 'tab=coverage';
  runApi({}, { [`GET ${w}/runs/run-1/coverage`]: { body: { ...data.coverage(), gaps: [] } } });
  show(runScreen);
  expect(await screen.findByText('Every planned unit has a result.')).toBeInTheDocument();
  expect(screen.getByText('Every file was a part of the analysis.')).toBeInTheDocument();
});

test('links have a picture and a table', async () => {
  address.query = 'tab=graph';
  runApi({}, { [`GET ${w}/runs/run-1/graph`]: { body: { links: [data.link(), data.link({ consumer: 'api', provider: 'web', strength: 'weak' }), data.link({ consumer: null, note: 'Others can exist.' })], cycles: [['web', 'api', 'web']], impact: [] } } });
  show(runScreen);
  expect(await screen.findByRole('img', { name: /Picture of the links/ })).toBeInTheDocument();
  expect(screen.getByText(/web → api → web/)).toBeInTheDocument();
  expect(screen.getByText('Others can exist.')).toBeInTheDocument();
});

test.each([['running', 'The links are known after the planning.'], ['succeeded', 'No links were found between the repositories of this audit.']] as const)('no links in a %s run: %s', async (status, text) => {
  address.query = 'tab=graph';
  runApi({ status }, { [`GET ${w}/runs/run-1/graph`]: { body: { links: [], cycles: [], impact: [] } } });
  show(runScreen);
  expect(await screen.findByText(text)).toBeInTheDocument();
});

test('missing token numbers are unknown, not zero', async () => {
  address.query = 'tab=usage';
  runApi({}, { [`GET ${w}/runs/run-1/usage`]: { body: [{ provider: 'fake', model: null, stage: 'analyze', calls: 3, failedCalls: 0, callsWithoutUsage: 3, inputTokens: null, cachedInputTokens: null, outputTokens: 1200, estimatedTokens: 48000, seconds: 1 }] } });
  const user = show(runScreen);
  const table = await screen.findByRole('table');
  expect(within(table).getByText('unknown')).toBeInTheDocument();
  expect(within(table).getByText('not reported')).toBeInTheDocument();
  expect(within(table).getByText('1,200')).toBeInTheDocument();
  await user.click(screen.getByRole('tab', { name: 'Overview' }));
  expect(router.replace).toHaveBeenCalledWith('/w/shop/runs', { scroll: false });
});

test('a new audit is started once with one key', async () => {
  const calls = stubApi({ [`GET ${w}/runs`]: { body: { items: [], nextCursor: null } }, [`GET ${w}`]: { body: data.workspace }, [`POST ${w}/runs`]: { status: 201, body: data.run() } });
  const user = show(<RunsScreen workspace="shop" />);

  expect(await screen.findByText('There are no audits yet.')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Start an audit' }));
  const dialog = await screen.findByRole('dialog');
  await user.click(await within(dialog).findByRole('checkbox', { name: 'orders-web' }));
  await user.click(within(dialog).getByRole('checkbox', { name: 'orders-api' }));
  expect(within(dialog).getByRole('button', { name: 'Start' })).toBeDisabled();
  await user.click(within(dialog).getByRole('checkbox', { name: 'orders-api' }));
  // Each mode says what it does.
  expect(within(dialog).getByRole('radio', { name: 'Changes only' })).toHaveAccessibleDescription(/what has changed since the last audit/);
  await user.click(within(dialog).getByRole('radio', { name: 'Changes only' }));
  await user.click(within(dialog).getByRole('button', { name: 'Start' }));

  await waitFor(() => expect(router.push).toHaveBeenCalledWith('/w/shop/runs/run-1'));
  const posts = calls.filter((call) => call.method === 'POST');
  expect(posts).toHaveLength(1);
  expect(posts[0]).toMatchObject({ body: { mode: 'incremental', repositories: ['orders-api'] } });
  expect(posts[0]!.headers.get('idempotency-key')).toBeTruthy();
});

test('a repeated start keeps its key, a changed one gets a new key', async () => {
  const calls = stubApi({ [`GET ${w}/runs`]: empty, [`GET ${w}`]: { body: data.workspace }, [`POST ${w}/runs`]: { status: 503, body: {} } });
  const user = show(<RunsScreen workspace="shop" />);
  await user.click(await screen.findByRole('button', { name: 'Start an audit' }));
  const dialog = await screen.findByRole('dialog');
  const start = async (count: number) => {
    await user.click(await within(dialog).findByRole('button', { name: 'Start' }));
    await waitFor(() => expect(calls.filter((call) => call.method === 'POST')).toHaveLength(count));
    expect(await within(dialog).findByText('The request failed (code 503).')).toBeInTheDocument();
  };
  await start(1);
  await start(2);
  await user.click(within(dialog).getByRole('checkbox', { name: 'orders-web' }));
  await start(3);

  const keys = calls.filter((call) => call.method === 'POST').map((call) => call.headers.get('idempotency-key'));
  expect(keys[1]).toBe(keys[0]);
  expect(keys[2]).not.toBe(keys[0]);
});

test('a viewer sees the runs and no start', async () => {
  stubApi({ [`GET ${w}/runs`]: { body: { items: [data.run(), data.run({ id: 'run-2', scheduleId: 'nightly', status: 'failed' })], nextCursor: 'next' } } });
  const user = show(<RunsScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText('schedule nightly')).toBeInTheDocument();
  expect(within(screen.getByRole('table')).getByText('Failed')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Start an audit' })).not.toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Next page' }));
  expect(router.replace).toHaveBeenCalledWith('/w/shop/runs?cursor=next', { scroll: false });
});

test.each([[403, 'Your role does not allow this.'], [404, 'There is no such object, or you have no access to it.'], [500, 'The request failed (code 500).']])('an answer %s is explained', async (status, text) => {
  stubApi({ [`GET ${w}/runs`]: { status, body: {} } });
  show(<RunsScreen workspace="shop" />);
  expect(await screen.findByText(text)).toBeInTheDocument();
  expect(screen.queryByText('There are no audits yet.')).not.toBeInTheDocument();
});

test('a failed request can be repeated, and a wrong one says why', async () => {
  let answer: Answer = { status: 400, body: { detail: 'The cursor is not valid.' } };
  stubApi({ [`GET ${w}/runs`]: () => answer as { status: number } });
  const user = show(<RunsScreen workspace="shop" />);
  expect(await screen.findByText(/The cursor is not valid\./)).toBeInTheDocument();
  answer = empty;
  await user.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText('There are no audits yet.')).toBeInTheDocument();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

test('filters of the findings live in the address', async () => {
  address.path = '/w/shop/findings';
  address.query = 'severity=high&cursor=old';
  const calls = stubApi({ [`GET ${w}/findings`]: { body: { items: [data.finding().finding], nextCursor: null } }, [`GET ${w}`]: { body: data.workspace } });
  const user = show(<FindingsScreen workspace="shop" />);

  expect(await screen.findByRole('link', { name: 'A field can be null' })).toHaveAttribute('href', '/w/shop/findings/finding-1');
  const query = new URL(calls.find((call) => call.path.includes('/findings'))!.path, 'http://x').searchParams;
  expect([query.getAll('status'), query.getAll('severity'), query.get('cursor')]).toEqual([['open', 'regressed'], ['high'], 'old']);
  await user.selectOptions(screen.getByLabelText('Status'), 'resolved');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings?severity=high&status=resolved', { scroll: false });
  await user.selectOptions(screen.getByLabelText('Repository'), 'orders-web');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings?severity=high&repository=orders-web', { scroll: false });
});

test('no findings does not mean no defects', async () => {
  address.query = 'status=all';
  const calls = stubApi({ [`GET ${w}/findings`]: empty, [`GET ${w}`]: { body: data.workspace } });
  show(<FindingsScreen workspace="shop" />);
  expect(await screen.findByText(/It says nothing about code that was not checked/)).toBeInTheDocument();
  expect(calls.find((call) => call.path.includes('/findings'))!.path).not.toContain('status');
});

const findingApi = (more: Record<string, Answer> = {}) => stubApi({ [`GET ${w}/findings/finding-1`]: { body: data.finding() }, [`GET ${w}/findings/finding-1/evidence`]: { body: data.evidence }, [`GET ${w}/findings/finding-1/issues`]: { body: [] }, [`GET ${w}/publish-targets`]: { body: [] }, [`GET ${w}/findings/finding-1/patches`]: { body: { problem: 'The settings do not allow repairs for this repository.', commit: null, destination: null, items: [] } }, ...more });
const findingScreen = <FindingScreen workspace="shop" finding="finding-1" />;

test('a finding shows its places once each, and texts of an agent stay text', async () => {
  findingApi();
  show(findingScreen, { role: 'viewer' });

  expect(await screen.findAllByRole('article')).toHaveLength(3);
  const first = screen.getByRole('article', { name: 'orders-api: src/a.cs, lines 8–9' });
  expect(within(first).getByText('named by the analysis, read again by the independent check')).toBeInTheDocument();
  expect(within(first).getByText('9')).toBeInTheDocument();
  expect(screen.getByText('speaks against it')).toBeInTheDocument();
  expect(screen.getByText('<img src=x onerror=alert(1)>')).toBeInTheDocument();
  expect(screen.getByText('Shows the defect')).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Download the test and its result' })).toHaveAttribute('href', `${w}/artifacts/${'d'.repeat(64)}`);
  expect(document.querySelector('img')).toBeNull();
  expect(screen.queryByRole('heading', { name: 'Decision' })).not.toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Audit of version 1' })).toHaveAttribute('href', '/w/shop/runs/run-1');
});

test.each([[false, 'No, from reading the code', 1], [true, 'Yes, by a test', 0]] as const)('a finding with reproduced %s says how far to trust it', async (reproduced, words, warnings) => {
  findingApi({ [`GET ${w}/findings/finding-1`]: { body: data.finding({ reproduced }) } });
  show(findingScreen, { role: 'viewer' });
  expect(await screen.findByText(words)).toBeInTheDocument();
  expect(screen.queryAllByText(/No test reproduced this defect/)).toHaveLength(warnings);
});

test.each([['defect', 'A person confirmed the defect', 'It is a defect: write another reason'], ['reopened', 'Opened again by a person', 'It is a defect and has to be repaired']] as const)('an open finding says what a person decided: %s', async (kind, words, next) => {
  const details = data.finding({ decision: { actor: 'rita', at: data.at, kind } });
  findingApi({ [`GET ${w}/findings/finding-1`]: { body: { ...details, confirmedBy: 'run-1', history: [...details.history, { version: 2, at: data.at, actor: 'rita', status: 'open', reason: 'Ours.', runId: null, expiresAt: null, decision: kind }] } } });
  show(findingScreen, { role: 'reviewer' });
  expect(await screen.findAllByText(new RegExp(words))).toHaveLength(2);
  expect(screen.getByRole('radio', { name: next })).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'The audit that confirmed it last' })).toHaveAttribute('href', '/w/shop/runs/run-1');
});

test('a decided finding says why it cannot be repaired now', async () => {
  findingApi({ [`GET ${w}/findings/finding-1`]: { body: data.finding({ status: 'acceptedRisk' }) } });
  show(findingScreen, { role: 'operator' });
  expect(await screen.findByText(/open it again first/)).toBeInTheDocument();
});

test('a plan that waits is named, and no second one is offered', async () => {
  const target = { id: 'tracker', kind: 'gitHub', enabled: true, destination: 'team/orders', repositories: ['orders-api', 'orders-web'], minSeverity: 'low', labels: [] };
  const calls = findingApi({
    [`GET ${w}/publish-targets`]: { body: [target] },
    [`GET ${w}/publications`]: { body: { items: [{ id: 'p1', target: 'tracker', destination: 'team/orders', state: 'planned', issues: 1, createdBy: 'a', createdAt: data.at, approvedBy: null, approvedAt: null }], nextCursor: null } },
  });
  show(findingScreen, { role: 'reviewer' });
  expect(await screen.findByRole('link', { name: 'A plan for team/orders waits for approval already' })).toHaveAttribute('href', '/w/shop/publications/p1');
  expect(screen.queryByRole('button', { name: /plan for tracker/i })).not.toBeInTheDocument();
  expect(calls.some((call) => call.path.includes('finding=finding-1'))).toBe(true);
});

test('a decision needs a choice and a reason and names the version it was made for', async () => {
  const calls = findingApi({ [`POST ${w}/findings/finding-1/triage`]: { body: data.finding({ status: 'acceptedRisk', version: 8 }).finding } });
  const user = show(findingScreen, { role: 'reviewer' });

  await user.click(await screen.findByRole('button', { name: 'Save the decision' }));
  expect(screen.getByRole('radiogroup')).toHaveAccessibleDescription('Choose a decision.');
  expect(screen.getAllByRole('radio')[0]).toHaveFocus();
  expect(screen.getByText('Enter a reason.')).toBeInTheDocument();
  expect(calls.some((call) => call.method === 'POST')).toBe(false);

  await user.click(screen.getByRole('radio', { name: 'Accept the risk' }));
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));
  expect(screen.getByLabelText(/Reason/)).toHaveFocus();
  await user.type(screen.getByLabelText(/Reason/), ' Known. ');
  await user.type(screen.getByLabelText('Valid until'), '2099-02-01');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));

  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
    status: 'acceptedRisk', reason: 'Known.', expectedVersion: 7, expiresAt: new Date('2099-02-01T23:59:59').toISOString(),
  }));
});

test('a decision about an old state is refused in words', async () => {
  findingApi({ [`POST ${w}/findings/finding-1/triage`]: { status: 409, body: {} } });
  const user = show(findingScreen);
  await user.click(await screen.findByRole('radio', { name: 'Not a defect' }));
  await user.type(screen.getByLabelText(/Reason/), 'Checked.');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));
  expect(await screen.findByText(/Somebody changed it in the meantime/)).toBeInTheDocument();
  expect(screen.getByLabelText(/Reason/)).toHaveValue('Checked.');
});

test.each([['codeChanged', 'Repaired'], ['sameCode', 'Refuted'], ['codeGone', 'Code removed'], [null, 'Resolved']] as const)('a resolved finding says what is known: %s', async (resolution, words) => {
  findingApi({ [`GET ${w}/findings/finding-1`]: { body: data.finding({ status: 'resolved', resolution }) } });
  show(findingScreen, { role: 'viewer' });
  expect(await screen.findByText(words)).toBeInTheDocument();
  expect(screen.queryAllByText(/nobody repaired it/)).toHaveLength(resolution === 'sameCode' ? 1 : 0);
});

test('a check that could not decide is seen at the finding', async () => {
  const lastCheck = { runId: 'run-2', at: data.at, status: 'inconclusive', reason: 'The caller is not shown.', missing: ['The code of the caller.'] };
  findingApi({ [`GET ${w}/findings/finding-1`]: { body: { ...data.finding(), lastCheck } } });
  show(findingScreen, { role: 'viewer' });
  const note = within((await screen.findByText(/The last check could not decide/)).closest<HTMLElement>('[role=alert]')!);
  expect(note.getByText('The caller is not shown.')).toBeInTheDocument();
  expect(note.getByText('The code of the caller.')).toBeInTheDocument();
  expect(note.getByRole('link')).toHaveAttribute('href', '/w/shop/runs/run-2');
});

test('a decision of somebody else does not take away what was written', async () => {
  let state = data.finding();
  const calls = findingApi({
    [`GET ${w}/findings/finding-1`]: () => ({ body: state }),
    [`POST ${w}/findings/finding-1/triage`]: () => {
      if (state.finding.version === 7) {
        const other = data.finding({ status: 'suppressed', version: 8 });
        state = { ...other, history: [...other.history, { version: 8, at: data.at, actor: 'rita', status: 'suppressed', reason: 'Later.', runId: null, expiresAt: null }] };
        return { status: 412 };
      }

      state = data.finding({ status: 'falsePositive', version: 9 });
      return { body: { id: 'finding-1', status: 'falsePositive', version: 9 } };
    },
  });
  const user = show(findingScreen, { role: 'reviewer' });
  await user.click(await screen.findByRole('radio', { name: 'Not a defect' }));
  await user.type(screen.getByLabelText(/Reason/), 'Checked.');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));

  expect(await screen.findByText(/rita changed this finding. It is now: Hidden. The reason: Later. Your text is still here/)).toBeInTheDocument();
  expect(screen.getByLabelText(/Reason/)).toHaveValue('Checked.');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));
  await waitFor(() => expect(screen.getByLabelText(/Reason/)).toHaveValue(''));
  expect(calls.filter((call) => call.method === 'POST').map((call) => (call.body as { expectedVersion: number }).expectedVersion)).toEqual([7, 8]);
  expect(screen.queryByText(/Your text is still here/)).not.toBeInTheDocument();
});

test('an accepted risk gets another end, but not one in the past', async () => {
  const calls = findingApi({
    [`GET ${w}/findings/finding-1`]: { body: data.finding({ status: 'acceptedRisk', expiresAt: data.at }) },
    [`POST ${w}/findings/finding-1/triage`]: { body: { id: 'finding-1', status: 'acceptedRisk', version: 8 } },
  });
  const user = show(findingScreen, { role: 'reviewer' });
  await user.click(await screen.findByRole('radio', { name: 'Another reason or end of this decision' }));
  await user.type(screen.getByLabelText(/Reason/), 'Longer.');
  await user.type(screen.getByLabelText('Valid until'), '2020-02-01');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));
  expect(screen.getByLabelText('Valid until')).toHaveFocus();
  expect(screen.getByLabelText('Valid until')).toHaveAccessibleDescription('Choose a day that is not over.');
  expect(calls.some((call) => call.method === 'POST')).toBe(false);

  await user.clear(screen.getByLabelText('Valid until'));
  await user.type(screen.getByLabelText('Valid until'), '2099-02-01');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));
  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ status: 'acceptedRisk', reason: 'Longer.' }));
});

test('an operator has a finding checked again, once', async () => {
  let refuse = true;
  const calls = findingApi({ [`POST ${w}/findings/finding-1/recheck`]: () => (refuse ? { status: 500 } : { status: 202, body: { id: 'run-9', status: 'queued' } }) });
  const user = show(findingScreen, { role: 'operator' });

  await user.click(await screen.findByRole('button', { name: 'Start the audit' }));
  expect(await screen.findByRole('alert')).toBeInTheDocument();
  refuse = false;
  await user.click(screen.getByRole('button', { name: 'Start the audit' }));

  await waitFor(() => expect(router.push).toHaveBeenCalledWith('/w/shop/runs/run-9'));
  const keys = calls.filter((call) => call.method === 'POST').map((call) => call.headers.get('idempotency-key'));
  expect(keys).toHaveLength(2);
  expect(new Set(keys).size).toBe(1);
});

test.each([['reviewer', 'open'], ['operator', 'falsePositive']] as const)('a %s cannot ask for a check of a finding that is %s', async (role, status) => {
  stubApi({ [`GET ${w}/findings/finding-1`]: { body: data.finding({ status }) }, [`GET ${w}/findings/finding-1/evidence`]: { body: data.evidence } });
  show(findingScreen, { role });
  expect(await screen.findByRole('heading', { name: 'Decision' })).toBeInTheDocument();
  expect(screen.queryByRole('heading', { name: 'Check again' })).not.toBeInTheDocument();
});

test('a lost evidence file is not an empty one', async () => {
  findingApi({ [`GET ${w}/findings/finding-1/evidence`]: { status: 404, body: {} } });
  show(findingScreen, { locale: 'ru' });
  expect(await screen.findByText('Файл доказательств больше не доступен.')).toBeInTheDocument();
});

test('signing in: an empty token, a refused one, no answer, and a good one', async () => {
  let answer: Answer = { status: 401 };
  const calls = stubApi({ 'POST /api/session': () => (typeof answer === 'function' ? answer() : answer) });
  const user = show(<SignInForm version={null} returnTo="/w/shop/runs" />);
  const button = screen.getByRole('button', { name: 'Sign in' });

  expect(screen.getByText('The API is not available.')).toBeInTheDocument();
  await user.click(button);
  expect(screen.getByText('Enter the token.')).toBeInTheDocument();
  expect(calls).toHaveLength(0);
  await user.type(screen.getByLabelText(/Access token/), 'token');
  await user.click(button);
  expect(await screen.findByText(/The token is not accepted/)).toBeInTheDocument();
  answer = () => Promise.reject(new TypeError('network'));
  await user.click(button);
  expect(await screen.findByText(/Try again later/)).toBeInTheDocument();
  expect(leaveTo).not.toHaveBeenCalled();
  answer = { status: 204 };
  await user.click(button);
  await waitFor(() => expect(leaveTo).toHaveBeenCalledWith('/w/shop/runs'));
});

test('the shell knows where it is, changes the language and signs out', async () => {
  const calls = stubApi({ 'DELETE /api/session': { status: 204 } });
  const user = show(<Shell caller={data.caller('viewer')}>content</Shell>);
  expect(screen.getByRole('link', { name: 'Audits' })).toHaveAttribute('aria-current', 'page');
  expect(screen.getByRole('link', { name: 'Findings' })).not.toHaveAttribute('aria-current');
  await user.selectOptions(screen.getByLabelText('Language'), 'ru');
  expect(document.cookie).toContain('auditmesh-locale=ru');
  expect(router.refresh).toHaveBeenCalled();
  await user.click(screen.getByRole('button', { name: 'Sign out' }));
  await waitFor(() => expect(leaveTo).toHaveBeenCalledWith('/sign-in'));
  expect(calls[0]!.method).toBe('DELETE');
});

test('workspaces are listed, and their absence is explained', async () => {
  let items = [{ id: 'shop', repositories: 1 }];
  stubApi({ 'GET /api/v1/workspaces': () => ({ body: items }) });
  show(<WorkspacesScreen />);
  expect(await screen.findByText('1 repository')).toBeInTheDocument();
  items = [];
  show(<WorkspacesScreen />);
  expect(await screen.findByText(/No workspace is available to you/)).toBeInTheDocument();
});

const step = (changes: object = {}) => ({ id: '1', stage: 'analyze', key: 'orders-api/src', status: 'failed', attempts: 2, availableAt: data.at, deferReason: null, error: 'The answer is not valid.', ...changes });

test('every step tells how often it was tried and why it failed', async () => {
  address.query = 'tab=work&task=failed';
  const calls = runApi({}, {
    [`GET ${w}/runs/run-1/tasks`]: { body: { items: [step(), step({ id: '2', key: 'orders-web/src', status: 'pending', error: null, deferReason: 'The provider is busy.' })], nextCursor: null } },
    [`GET ${w}/runs/run-1/tasks/1/attempts`]: { body: { items: [{ number: 2, startedAt: data.at, finishedAt: '2026-01-05T09:01:05Z', outcome: 'failed', error: 'Out of time.' }, { number: 1, startedAt: data.at, finishedAt: null, outcome: null, error: null }], nextCursor: 'more' } },
  });
  const user = show(runScreen);

  expect(await screen.findByText('The answer is not valid.')).toBeInTheDocument();
  expect(screen.getByText('The provider is busy.')).toBeInTheDocument();
  expect(calls.find((call) => call.path.includes('/tasks'))!.path).toContain('status=failed');
  expect(calls.some((call) => call.path.includes('/attempts'))).toBe(false);
  await user.click(screen.getByRole('button', { name: /Show attempts: .*orders-api\/src/ }));
  const dialog = await screen.findByRole('dialog');
  expect(await within(dialog).findByText('Out of time.')).toBeInTheDocument();
  expect(within(dialog).getByText('0:01:05')).toBeInTheDocument();
  expect(within(dialog).getByText('No end recorded')).toBeInTheDocument();
  expect(within(dialog).getByText('Only the last 20 are shown.')).toBeInTheDocument();
  await user.click(within(dialog).getByRole('button', { name: 'Close' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  await user.selectOptions(screen.getByLabelText('Status'), 'blocked');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?tab=work&task=blocked', { scroll: false });
});

test('steps without attempts, and no steps at all, are explained', async () => {
  address.query = 'tab=work';
  let items = [step({ attempts: 0, status: 'pending', error: null })];
  runApi({}, { [`GET ${w}/runs/run-1/tasks`]: () => ({ body: { items, nextCursor: null } }), [`GET ${w}/runs/run-1/tasks/1/attempts`]: empty });
  const user = show(runScreen);
  await user.click(await screen.findByRole('button', { name: /^Show attempts:/ }));
  expect(await screen.findByText('It was not tried yet.')).toBeInTheDocument();
  items = [];
  show(runScreen);
  expect(await screen.findByText('No step fits this filter.')).toBeInTheDocument();
});

test('a lost connection shows how old the state is, and the state comes back by itself', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
  try {
    let lost = false;
    let status: 'running' | 'partial' = 'running';
    runApi({}, { [`GET ${w}/runs/run-1`]: () => (lost ? { status: 503, body: {} } : { body: data.details({ status, finishedAt: null }) }) });
    show(runScreen);
    expect(await screen.findByText(/audit is running/)).toBeInTheDocument();
    lost = true;
    await act(() => vi.advanceTimersByTimeAsync(2_500));
    expect(await screen.findByText(/^What you see below is from/)).toBeInTheDocument();
    expect(screen.getByText(/audit is running/)).toBeInTheDocument();
    lost = false;
    status = 'partial';
    await act(() => vi.advanceTimersByTimeAsync(2_500));
    expect(await screen.findByText(/not everything was checked/)).toBeInTheDocument();
    expect(screen.queryByText(/^What you see below is from/)).not.toBeInTheDocument();
  } finally {
    vi.useRealTimers();
  }
});

test('the budget says how much of it is used', async () => {
  address.query = 'tab=usage';
  runApi({}, { [`GET ${w}/runs/run-1/usage`]: { body: [] } });
  show(runScreen);
  expect(await screen.findByText('3 of 200')).toBeInTheDocument();
  expect(screen.getByText('48,000 of 2,000,000')).toBeInTheDocument();
});

test('another agent is a choice with a warning, and two clicks are one audit', async () => {
  const calls = stubApi({ [`GET ${w}/runs`]: empty, [`GET ${w}`]: { body: data.workspace }, [`POST ${w}/runs`]: { status: 201, body: data.run() } });
  const user = show(<RunsScreen workspace="shop" />);
  await user.click(await screen.findByRole('button', { name: 'Start an audit' }));
  const dialog = await screen.findByRole('dialog');
  const agent = await within(dialog).findByLabelText('Agent');
  expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument();
  await user.selectOptions(agent, 'codex');
  expect(within(dialog).getByRole('alert')).toHaveTextContent('Parts of the source code are sent to the agent codex');
  await user.dblClick(within(dialog).getByRole('button', { name: 'Start' }));

  await waitFor(() => expect(router.push).toHaveBeenCalled());
  const posts = calls.filter((call) => call.method === 'POST');
  expect(posts).toHaveLength(1);
  expect(posts[0]).toMatchObject({ body: { agent: { provider: 'codex' } } });
});

test.each([
  [{ enabled: false, available: false, pause: null }, /is not enabled in this installation/, true],
  [{ enabled: true, available: false, pause: null }, /does not answer now/, false],
  [{ enabled: true, available: true, pause: { reason: 'quota', retryAt: null } }, /are held back now/, false],
])('an agent that does not work says so before the start: %j', async (health, words, closed) => {
  stubApi({ [`GET ${w}/runs`]: empty, [`GET ${w}`]: { body: data.workspace }, 'GET /api/v1/providers': { body: [{ id: 'fake', enabled: true, available: true, pause: null }, { id: 'codex', ...health }] } });
  const user = show(<RunsScreen workspace="shop" />);
  await user.click(await screen.findByRole('button', { name: 'Start an audit' }));
  const dialog = within(await screen.findByRole('dialog'));
  await user.selectOptions(await dialog.findByLabelText('Agent'), '1');
  expect(await dialog.findByText(words)).toBeInTheDocument();
  expect(dialog.getByRole('button', { name: 'Start' }).hasAttribute('disabled')).toBe(closed);
});

test('a person can agree with a finding, and it stays open', async () => {
  const calls = findingApi({ [`POST ${w}/findings/finding-1/triage`]: { body: data.finding().finding } });
  const user = show(findingScreen, { role: 'reviewer' });
  await user.click(await screen.findByRole('radio', { name: 'It is a defect and has to be repaired' }));
  await user.type(screen.getByLabelText(/Reason/), 'Seen in the shop.');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));
  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ status: 'open', reason: 'Seen in the shop.' }));
});

test('an administrator sees the plans that wait', async () => {
  const row = { state: 'planned', issues: 2 };
  stubApi({
    [`GET ${w}/overview`]: { body: data.overview({ runs: [] }) }, [`GET ${w}`]: { body: data.workspace },
    [`GET ${w}/publications`]: { body: { items: [{ ...row, id: 'a' }, { ...row, id: 'b', issues: 0 }, { ...row, id: 'c', state: 'refused' }], nextCursor: null } },
  });
  show(<OverviewScreen workspace="shop" />);
  expect(await screen.findByRole('link', { name: '1 plan of issues waits for your approval' })).toHaveAttribute('href', '/w/shop/publications');
});

test('an administrator sees repairs that wait and decisions that end, and the list has the same filters', async () => {
  stubApi({
    [`GET ${w}/overview`]: { body: data.overview({ runs: [], repairsWaiting: 2, decisionsEnding: 1, endingBefore: data.at }) }, [`GET ${w}`]: { body: data.workspace },
  });
  show(<OverviewScreen workspace="shop" />);
  expect(await screen.findByRole('link', { name: '2 findings have a repair that waits for your approval' })).toHaveAttribute('href', '/w/shop/findings?status=all&repairWaiting=true');
  expect(screen.getByRole('link', { name: '1 decision ends within 7 days or has ended' })).toHaveAttribute('href', `/w/shop/findings?status=all&endsBefore=${encodeURIComponent(data.at)}`);
  cleanup();

  address.query = `status=all&repairWaiting=true&endsBefore=${encodeURIComponent(data.at)}`;
  const calls = stubApi({ [`GET ${w}/findings`]: { body: { items: [], nextCursor: null } }, [`GET ${w}`]: { body: data.workspace } });
  show(<FindingsScreen workspace="shop" />);
  expect(await screen.findByText('A repair waits for approval')).toBeInTheDocument();
  expect(screen.getByText(/The decision ends before/)).toBeInTheDocument();
  await waitFor(() => expect(calls.find((call) => call.path.includes('/findings'))?.path).toMatch(/endsBefore=.*repairWaiting=true|repairWaiting=true.*endsBefore=/));
});

test('the overview begins with what needs a person, and only with that', async () => {
  const api = {
    [`GET ${w}/overview`]: { body: data.overview() }, [`GET ${w}`]: { body: data.workspace }, [`GET ${w}/approvals`]: { body: { items: [{ id: 'a', canDecide: true }, { id: 'b', canDecide: false }], nextCursor: null } },
    'GET /api/v1/providers': { body: [{ id: 'codex', enabled: true, available: false, pause: null }, { id: 'claude', enabled: false, available: false, pause: null }] },
    'GET /api/v1/system/state': { body: { alerts: ['runsBlocked', 'lowSpace'] } },
  };
  stubApi(api);
  show(<OverviewScreen workspace="shop" />, { role: 'operator' });
  const list = within(await screen.findByRole('region', { name: 'Needs attention' }));
  expect(await list.findByRole('link', { name: /Less than 2 GB is free/ })).toHaveAttribute('href', '/w/shop/system?tab=state');
  expect(list.getByRole('link', { name: '1 audit needs an operator' })).toHaveAttribute('href', '/w/shop/runs?status=blocked');
  expect(await list.findByRole('link', { name: '1 request waits for your decision' })).toHaveAttribute('href', '/w/shop/approvals');
  // The workspace does not use the other agent.
  expect(await list.findByRole('link', { name: 'The agent codex: Does not work' })).toHaveAttribute('href', '/w/shop/system');
  expect(list.getByRole('link', { name: 'The last audit of 1 repository did not check everything' })).toHaveAttribute('href', '/w/shop/repositories?coverage=incomplete');
  // An operator cannot allow a repair, and a decision belongs to a reviewer.
  expect(list.getAllByRole('link')).toHaveLength(5);
  cleanup();

  const calls = stubApi({ ...api, [`GET ${w}/overview`]: { body: data.overview({ runs: [{ status: 'blocked', count: 1 }] }) } });
  show(<OverviewScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText('Nothing waits for your decision.')).toBeInTheDocument();
  expect(screen.queryByText('Needs attention')).not.toBeInTheDocument();
  expect(calls.some((call) => call.path.includes('system/state') || call.path.includes('providers') || call.path.includes('approvals'))).toBe(false);
});

test('the overview says when nothing waits, and does not say it when it could not ask', async () => {
  const api = {
    [`GET ${w}/overview`]: { body: data.overview({ runs: [] }) }, [`GET ${w}`]: { body: data.workspace },
    // Switched off on purpose, and no audit begins with it.
    'GET /api/v1/providers': { body: [{ id: 'claude', enabled: false, available: false, pause: null }] },
  };
  stubApi(api);
  show(<OverviewScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText('Nothing waits for your decision.')).toBeInTheDocument();
  cleanup();

  const asked = {
    ...api, [`GET ${w}/overview`]: { body: data.overview({ runs: [], repositories: { total: 1, complete: 1, incomplete: 0, unknown: 0 } }) },
    [`GET ${w}/approvals`]: empty, 'GET /api/v1/system/state': { body: { alerts: [] } },
  };
  stubApi(asked);
  show(<OverviewScreen workspace="shop" />, { role: 'operator' });
  expect(await screen.findByText('Nothing waits for your decision.')).toBeInTheDocument();
  cleanup();

  stubApi({ ...asked, 'GET /api/v1/providers': { status: 503 } });
  show(<OverviewScreen workspace="shop" />, { role: 'operator' });
  expect(await screen.findByText(/could not be checked/)).toBeInTheDocument();
  expect(screen.queryByText('Nothing waits for your decision.')).not.toBeInTheDocument();
});

test('filters of the audits live in the address', async () => {
  address.query = 'status=partial&repository=orders-api&cursor=old';
  const calls = stubApi({ [`GET ${w}/runs`]: empty, [`GET ${w}`]: { body: data.workspace } });
  const user = show(<RunsScreen workspace="shop" />);
  expect(await screen.findByText('No audit fits these filters.')).toBeInTheDocument();
  const query = new URL(calls.find((call) => call.path.includes('/runs'))!.path, 'http://x').searchParams;
  expect([query.get('status'), query.get('repository'), query.get('cursor')]).toEqual(['partial', 'orders-api', 'old']);
  await user.selectOptions(screen.getByLabelText('Status'), '');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?repository=orders-api', { scroll: false });
  await user.selectOptions(await screen.findByLabelText('Repository'), 'orders-web');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?status=partial&repository=orders-web', { scroll: false });
});

test('findings are searched and sorted by the API, not by the page', async () => {
  address.path = '/w/shop/findings';
  address.query = 'text=null&sort=severity&cursor=old';
  const calls = stubApi({ [`GET ${w}/findings`]: empty, [`GET ${w}`]: { body: data.workspace } });
  const user = show(<FindingsScreen workspace="shop" />);
  const field = await screen.findByRole('searchbox', { name: 'Title or rule' });
  expect(field).toHaveValue('null');
  const query = new URL(calls.find((call) => call.path.includes('/findings'))!.path, 'http://x').searchParams;
  expect([query.get('text'), query.get('sort')]).toEqual(['null', 'severity']);
  await user.clear(field);
  await user.type(field, ' retry {Enter}');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings?text=retry&sort=severity', { scroll: false });
  await user.selectOptions(screen.getByLabelText('Order'), 'newest');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings?text=null', { scroll: false });
});

test('numbers of the overview lead to the list with the same filter', async () => {
  address.path = '/w/shop';
  const calls = stubApi({ [`GET ${w}/overview`]: { body: data.overview() } });
  const user = show(<OverviewScreen workspace="shop" />);
  const since = encodeURIComponent(data.at);

  expect(await screen.findByRole('link', { name: 'High: 4' })).toHaveAttribute('href', '/w/shop/findings?severity=high');
  expect(screen.getByRole('link', { name: 'New: 2' })).toHaveAttribute('href', `/w/shop/findings?status=all&newSince=${since}`);
  expect(screen.getByRole('link', { name: 'Returned: 1' })).toHaveAttribute('href', `/w/shop/findings?status=regressed&changedSince=${since}`);
  expect(screen.getByRole('link', { name: 'Not a defect: 5' })).toHaveAttribute('href', '/w/shop/findings?status=falsePositive');
  // An audit that waits is counted whenever it was created, a finished one only in the period.
  expect(screen.getByRole('link', { name: 'Blocked: 1' })).toHaveAttribute('href', '/w/shop/runs?status=blocked');
  expect(screen.getByRole('link', { name: 'Partial: 2' })).toHaveAttribute('href', `/w/shop/runs?status=partial&since=${since}`);
  expect(screen.getByText('10 of 12')).toBeInTheDocument();
  expect(screen.getAllByText('unknown')).toHaveLength(2);
  await user.selectOptions(screen.getByLabelText('Period'), '90');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop?days=90', { scroll: false });
  expect(calls[0]!.path).toContain('days=30');
});

test.each([
  [{ total: 3, complete: 1, incomplete: 1, unknown: 1 }, 'The numbers say nothing about what was not checked.', 'MuiAlert-colorWarning'],
  [{ total: 0, complete: 0, incomplete: 0, unknown: 0 }, 'This does not mean that the code has no defects.', 'MuiAlert-colorWarning'],
  [{ total: 2, complete: 2, incomplete: 0, unknown: 0 }, 'This does not mean that the code has no defects.', 'MuiAlert-colorInfo'],
])('no open finding is never called clean: %o', async (repositories, text, look) => {
  stubApi({ [`GET ${w}/overview`]: { body: data.overview({ findings: [], runs: [], lastComplete: null, repositories }) } });
  show(<OverviewScreen workspace="shop" />);
  expect(await screen.findByText(text)).toBeInTheDocument();
  expect(screen.getByRole('status')).toHaveClass(look);
  expect(screen.getByRole('link', { name: 'Critical: 0' })).toBeInTheDocument();
  expect(screen.getByText('No audit has checked everything planned yet.')).toBeInTheDocument();
  expect(screen.getByText('There was no audit in this period.')).toBeInTheDocument();
});

test('repositories tell what is known, and one of them can be audited alone', async () => {
  address.path = '/w/shop/repositories';
  const calls = stubApi({ [`GET ${w}/repositories`]: { body: data.repositories }, [`GET ${w}`]: { body: data.workspace }, [`POST ${w}/runs`]: { status: 201, body: data.run() } });
  const user = show(<RepositoriesScreen workspace="shop" />, { role: 'operator' });

  const table = await screen.findByRole('table');
  expect(within(table).getByText('Not complete')).toBeInTheDocument();
  expect(within(table).getByText('No audit to see')).toBeInTheDocument();
  expect(within(table).getByText('10 of 12')).toBeInTheDocument();
  expect(within(table).getByRole('link', { name: 'Open findings of orders-api: 4' })).toHaveAttribute('href', '/w/shop/findings?repository=orders-api');
  expect(within(table).getByRole('link', { name: 'Show the links of orders-api' })).toHaveAttribute('href', '/w/shop/runs/run-0?tab=graph&repository=orders-api');
  expect(within(table).getByText('Not known: audit it together with others')).toBeInTheDocument();
  expect(within(table).getByRole('link', { name: /A later audit was stopped without results/ })).toHaveAttribute('href', '/w/shop/runs/run-2');
  await user.click(within(table).getByRole('button', { name: 'Start an audit of orders-web' }));
  const dialog = await screen.findByRole('dialog');
  expect(await within(dialog).findByRole('checkbox', { name: 'orders-web' })).toBeChecked();
  expect(within(dialog).getByRole('checkbox', { name: 'orders-api' })).not.toBeChecked();
  await user.click(within(dialog).getByRole('button', { name: 'Start' }));
  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ repositories: ['orders-web'] }));
});

test('a viewer filters the repositories and starts nothing', async () => {
  address.path = '/w/shop/repositories';
  address.query = 'coverage=complete';
  stubApi({ [`GET ${w}/repositories`]: { body: data.repositories } });
  const user = show(<RepositoriesScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText('No repository fits this filter.')).toBeInTheDocument();
  await user.selectOptions(screen.getByLabelText('State'), 'unknown');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/repositories?coverage=unknown', { scroll: false });
  expect(screen.queryByRole('button', { name: /Start/ })).not.toBeInTheDocument();
});

test('a moment that came with a link is shown and can be removed', async () => {
  address.query = `status=all&newSince=${encodeURIComponent(data.at)}&changedSince=nonsense`;
  const calls = stubApi({ [`GET ${w}/findings`]: empty, [`GET ${w}/runs`]: empty, [`GET ${w}`]: { body: data.workspace } });
  const user = show(<FindingsScreen workspace="shop" />);
  await screen.findByText(/There are no findings with these filters/);
  const query = new URL(calls.find((call) => call.path.includes('/findings'))!.path, 'http://x').searchParams;
  expect([query.get('newSince'), query.get('changedSince')]).toEqual([data.at, null]);
  const chip = screen.getByRole('button', { name: /^New since/ });
  chip.focus();
  await user.keyboard('{Delete}');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?status=all&changedSince=nonsense', { scroll: false });

  address.query = `since=${encodeURIComponent(data.at)}`;
  show(<RunsScreen workspace="shop" />);
  expect(await screen.findByText('No audit fits these filters.')).toBeInTheDocument();
  expect(calls.find((call) => call.path.includes('/runs?'))!.path).toContain('since=2026');
});

test('a changed contract shows both descriptions, what differs and what was not compared', async () => {
  address.query = 'tab=graph&compatibility=breaking';
  const place = { repository: 'orders-api', commit: 'b'.repeat(40), path: 'openapi.json', line: 7, objectId: 'c', version: '1.4.0' };
  runApi({}, {
    [`GET ${w}/runs/run-1/graph`]: {
      body: {
        links: [
          data.link({
            compatibility: 'breaking',
            comparisons: [
              { basis: 'earlierCommit', result: 'breaking', before: place, after: { ...place, version: null, line: 9 }, changes: [{ effect: 'breaking', element: 'response 200 body.name', text: 'Can be null now.' }], moreChanges: 2, notCompared: ['A reference leads out of the file.'] },
              { basis: 'consumerCopy', result: 'breaking', before: { ...place, repository: 'web' }, after: null },
            ],
          }),
          data.link({ contract: 'GET /same' }),
        ],
        cycles: [], impact: [],
      },
    },
  });
  const user = show(runScreen);

  expect(await screen.findByText('1 of 2 links')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Show GET /orders, web' }));
  const earlier = within(await screen.findByRole('region', { name: 'Compared with the earlier commit of the provider' }));
  expect(earlier.getByRole('row', { name: /response 200 body.name.*Can break the consumer.*Can be null now/ })).toBeInTheDocument();
  expect(earlier.getByText('orders-api: openapi.json:7')).toBeInTheDocument();
  expect(earlier.getByText('2 more differences are not listed.')).toBeInTheDocument();
  expect(earlier.getByText('A reference leads out of the file.')).toBeInTheDocument();
  expect(within(screen.getByRole('region', { name: 'Compared with the description the consumer holds' })).getByText('Not described any more')).toBeInTheDocument();
  await user.selectOptions(screen.getByLabelText('Change of the contract', { selector: 'select' }), '');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?tab=graph', { scroll: false });
});

test('a link shows the lines and commits of both sides, and a change shows whom it reaches', async () => {
  address.query = 'tab=graph&repository=orders-web&side=consumer&changed=orders-api';
  const details = data.details();
  details.run.repositories = ['orders-api', 'orders-web'];
  const calls = runApi({}, {
    [`GET ${w}/runs/run-1`]: { body: details },
    [`GET ${w}/runs/run-1/graph`]: {
      body: {
        links: [
          data.link({ consumer: 'orders-web', provider: 'orders-api', consumerPlaces: [{ path: 'src/orders.ts', line: 12 }], note: 'The field is optional.' }),
          data.link({ consumer: 'orders-api', provider: 'orders-web', type: 'npm' as never, contract: 'ui-kit' }),
        ],
        cycles: [], impact: [{ repository: 'orders-web', distance: 1 }],
      },
    },
  });
  const user = show(runScreen);

  expect(await screen.findByText('1 of 2 links')).toBeInTheDocument();
  expect(screen.queryByText(/ui-kit/)).not.toBeInTheDocument();
  await waitFor(() => expect(calls.some((call) => call.path.includes('changed=orders-api'))).toBe(true));
  expect(await screen.findByRole('columnheader', { name: 'Distance, 1 is direct' })).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Show GET /orders, orders-web' }));
  const dialog = await screen.findByRole('dialog', { name: 'GET /orders' });
  expect(within(dialog).getByText('src/orders.ts:12')).toBeInTheDocument();
  expect(within(dialog).getAllByText('a'.repeat(40))).toHaveLength(2);
  expect(within(dialog).getByText('No line in the source is known.')).toBeInTheDocument();
  expect(within(dialog).getByText('the settings')).toBeInTheDocument();
  await user.click(within(dialog).getByRole('button', { name: 'Close' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  await user.selectOptions(screen.getAllByLabelText('Repository')[0]!, '');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs?tab=graph&changed=orders-api', { scroll: false });
});

test('an error of the server has a number for its log', async () => {
  const trace = '4bf92f3577b34da6a3ce929d0e0e4736';
  stubApi({ [`GET ${w}/runs/run-1`]: { status: 500, body: { title: 'Error', traceId: `00-${trace}-00f067aa0ba902b7-01` } } });
  const user = show(runScreen);
  expect(await screen.findByText(trace)).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Copy: Number for the log of the server:' }));
  expect(await navigator.clipboard.readText()).toBe(trace);
});

test('the code around a place is shown, and the evidence in it is marked', async () => {
  const [place] = data.evidence.places;
  const around = { startLine: place!.anchor.startLine - 1, text: `void Before()\n${place!.excerpt}\nvoid After()` };
  findingApi({ [`GET ${w}/findings/finding-1/evidence`]: { body: { ...data.evidence, places: [{ ...place, around }] } } });
  show(findingScreen);
  const before = await screen.findByText((_, element) => element?.textContent === `${around.startLine}void Before()`);
  expect(before).not.toHaveAttribute('data-named');
  expect(before).toHaveTextContent(`${around.startLine}void Before()`);
  expect(document.querySelectorAll('[data-named]')).toHaveLength(place!.excerpt.split('\n').length);
  expect(screen.getByText(/The marked lines are the evidence/)).toBeInTheDocument();
});

test('a viewer learns who decides', async () => {
  findingApi();
  show(findingScreen, { role: 'viewer' });
  expect(await screen.findByText(/Decisions about it are made by others\. Needed role: Reviewer or higher/)).toBeInTheDocument();
});
