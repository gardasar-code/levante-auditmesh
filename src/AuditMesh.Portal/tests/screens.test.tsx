// @vitest-environment jsdom
import './navigation';

import { act, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, expect, test, vi } from 'vitest';

import { FindingScreen } from '@/components/findings/FindingScreen';
import { FindingsScreen } from '@/components/findings/FindingsScreen';
import { RunScreen } from '@/components/runs/RunScreen';
import { RunsScreen } from '@/components/runs/RunsScreen';
import { Shell } from '@/components/shell/Shell';
import { SignInForm } from '@/components/shell/SignInForm';
import { WorkspacesScreen } from '@/components/shell/WorkspacesScreen';
import { leaveTo } from '@/lib/leave';

import * as data from './data';
import { address, router, show, stubApi, type Answer } from './render';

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

test('stopping a run is asked for once more', async () => {
  const calls = runApi({ status: 'running' }, { [`POST ${w}/runs/run-1/cancel`]: { body: data.run({ status: 'running', cancelRequested: true }) } });
  const user = show(runScreen);

  await user.click(await screen.findByRole('button', { name: 'Stop the audit' }));
  expect(calls.some((call) => call.method === 'POST')).toBe(false);
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Stop' }));

  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.headers.get('idempotency-key')).toBeTruthy());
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

test('gaps, units without a result and silent sources are listed', async () => {
  address.query = 'tab=coverage';
  runApi({}, {
    [`GET ${w}/runs/run-1/coverage`]: { body: data.coverage({ deferred: 1 }) },
    [`GET ${w}/runs/run-1/units`]: { body: { items: [{ key: 'orders-api/src', status: 'deferred', reason: 'The limit is reached.' }], nextCursor: 'more' } },
    [`GET ${w}/runs/run-1/context`]: { body: [{ server: 'schema', capability: 'get', arguments: { subject: 'orders' }, status: 'unavailable', reason: 'No answer in time.' }] },
  });
  show(runScreen);

  expect((await screen.findAllByText('The limit is reached.')).length).toBeGreaterThan(0);
  expect(screen.getAllByText('Only the first 50 are shown.').length).toBeGreaterThan(0);
  expect(await screen.findByText('No parser for this language.')).toBeInTheDocument();
  expect(await screen.findByText('Unavailable')).toBeInTheDocument();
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
  expect(within(table).getAllByText('unknown')).toHaveLength(2);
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

const findingApi = (more: Record<string, Answer> = {}) => stubApi({ [`GET ${w}/findings/finding-1`]: { body: data.finding() }, [`GET ${w}/findings/finding-1/evidence`]: { body: data.evidence }, ...more });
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

test('a decision needs a choice and a reason and names the version it was made for', async () => {
  const calls = findingApi({ [`POST ${w}/findings/finding-1/triage`]: { body: data.finding({ status: 'acceptedRisk', version: 8 }).finding } });
  const user = show(findingScreen, { role: 'reviewer' });

  await user.click(await screen.findByRole('button', { name: 'Save the decision' }));
  expect(screen.getByText('Choose a decision.')).toBeInTheDocument();
  expect(screen.getByText('Enter a reason.')).toBeInTheDocument();
  expect(calls.some((call) => call.method === 'POST')).toBe(false);

  await user.click(screen.getByRole('radio', { name: 'Accept the risk' }));
  await user.type(screen.getByLabelText(/Reason/), ' Known. ');
  await user.type(screen.getByLabelText('Valid until'), '2027-02-01');
  await user.click(screen.getByRole('button', { name: 'Save the decision' }));

  await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
    status: 'acceptedRisk', reason: 'Known.', expectedVersion: 7, expiresAt: new Date('2027-02-01T23:59:59').toISOString(),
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
