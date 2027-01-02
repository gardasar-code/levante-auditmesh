// @vitest-environment jsdom
import './navigation';

import { act, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, expect, test, vi } from 'vitest';

import { FindingsScreen } from '@/components/findings/FindingsScreen';
import { topOf } from '@/components/overview/TrendChart';
import { TrendsScreen } from '@/components/overview/TrendsScreen';
import { formatTime } from '@/components/design/Time';
import { comparable } from '@/components/runs/CompareTab';
import { RunScreen } from '@/components/runs/RunScreen';
import { clusters } from '@/lib/graph';
import { addFilter, readFilters, withoutPage } from '@/lib/savedFilters';

import * as data from './data';
import { address, router, show, stubApi, type Answer } from './render';

const w = '/api/v1/workspaces/shop';
const cells = (table: HTMLElement) => [...(table as HTMLTableElement).rows].map((row) => [...row.cells].map((cell) => cell.textContent));

beforeEach(() => {
  vi.clearAllMocks();
  localStorage.clear();
  address.path = '/w/shop/trends';
  address.query = '';
});

test('two periods are compared over the repositories of both, and the rest is named', async () => {
  const calls = stubApi({ [`GET ${w}`]: { body: data.workspace }, [`GET ${w}/trends`]: { body: data.trends() } });
  address.query = 'days=90&repository=orders-api';
  const user = show(<TrendsScreen workspace="shop" />);

  expect(await screen.findByText('Repositories with a complete audit in both periods: 1 of 2.')).toBeInTheDocument();
  expect(calls.find((call) => call.path.includes('/trends'))?.path).toBe(`${w}/trends?days=90&repository=orders-api`);
  await user.selectOptions(screen.getByLabelText('Length of a period'), '30');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/trends?repository=orders-api', { scroll: false });
});

test('the difference has a sign, and a state of a repository has words', async () => {
  stubApi({ [`GET ${w}`]: { body: data.workspace }, [`GET ${w}/trends`]: { body: data.trends() } });
  show(<TrendsScreen workspace="shop" />);

  const periods = (await screen.findAllByRole('table'))[0]!;
  expect(cells(periods).slice(1)).toEqual([['Open at the end', '5', '3', '-2'], ['New', '2', '1', '-1'], ['Resolved', '0', '3', '+3'], ['of them refuted, the code did not change', '0', '1', '+1'], ['Returned', '0', '0', '0']]);
  expect(cells(screen.getAllByRole('table')[1]!)[1]?.slice(1)).toEqual(['unknown', 'unknown', '0', '0', '2']);
  expect(cells(screen.getAllByRole('table')[1]!).at(-1)?.slice(1)).toEqual(['7', '2', '1', '1', '0']);
  expect(cells(screen.getAllByRole('table')[2]!)[2]).toEqual(['orders-web', 'Checked only in part', 'No audit in the period, known from an earlier one']);
});

test('nothing is compared when no repository was checked in both periods', async () => {
  stubApi({ [`GET ${w}`]: { body: data.workspace }, [`GET ${w}/trends`]: { body: data.trends({ compared: [] }) } });
  show(<TrendsScreen workspace="shop" />);

  expect(await screen.findByText(/a comparison would mislead/)).toBeInTheDocument();
  expect(screen.getAllByRole('table')).toHaveLength(2);
});

test.each([[[0, 0], 2], [[3], 4], [[5], 6], [[7], 8], [[9], 10], [[11], 20], [[61], 80], [[230], 400]])('the scale of %j ends at %i', (values, top) => {
  expect(topOf(values)).toBe(top);
});

const runApi = (more: Record<string, Answer>, changes: Parameters<typeof data.details>[0] = {}) => stubApi({ [`GET ${w}/runs/run-1`]: { body: data.details(changes) }, ...more });

test('an audit is compared with an earlier one', async () => {
  address.path = '/w/shop/runs/run-1';
  address.query = 'tab=compare&base=run-0';
  const base = data.run({ id: 'run-0', finishedAt: '2026-01-04T09:00:00Z' });
  runApi({ [`GET ${w}/runs`]: { body: { items: [data.run(), base], nextCursor: null } }, [`GET ${w}/runs/run-1/comparison/run-0`]: { body: data.comparison({ base: { ...base, status: 'partial' } }) } });
  show(<RunScreen workspace="shop" run="run-1" />);

  expect(await screen.findByText(/One of the audits did not check everything/)).toBeInTheDocument();
  expect(screen.getByText(/only one of the audits has them: orders-web/)).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Download Markdown' })).toHaveAttribute('href', `${w}/runs/run-1/comparison/run-0/report`);
  expect(within(screen.getByLabelText('Earlier audit')).getAllByRole('option')).toHaveLength(1);
  const tables = screen.getAllByRole('table');
  expect(cells(tables[0]!)).toContainEqual(['Open findings', '4', '3']);
  expect(cells(tables[1]!)[1]).toEqual(['orders-api', 'a'.repeat(12), 'unknown']);
  expect(cells(tables[2]!).slice(1).map((row) => row.slice(2))).toEqual([['Not known yet', 'Open'], ['Open', 'Resolved']]);
  expect(cells(tables[3]!).slice(1).map((row) => [row[0], row[4], row[5]])).toEqual([['Added', 'None', 'Current'], ['Removed', 'Current', 'None'], ['Changed', 'Current, 1.0.0', 'Current, 2.0.0']]);
});

test('without a choice an audit is compared with the one before it, named by the time of the list', async () => {
  address.query = 'tab=compare';
  const base = data.run({ id: 'run-0', createdAt: '2026-01-04T08:00:00Z', finishedAt: '2026-01-04T09:00:00Z' });
  const oldest = data.run({ id: 'run-x', createdAt: '2026-01-03T08:00:00Z', finishedAt: '2026-01-03T09:00:00Z' });
  runApi({ [`GET ${w}/runs`]: { body: { items: [data.run(), base, oldest], nextCursor: null } }, [`GET ${w}/runs/run-1/comparison/run-0`]: { body: data.comparison({ base }) } });
  show(<RunScreen workspace="shop" run="run-1" />);

  expect(await screen.findByRole('link', { name: 'Download Markdown' })).toHaveAttribute('href', `${w}/runs/run-1/comparison/run-0/report`);
  expect(screen.getByLabelText('Earlier audit')).toHaveValue('run-0');
  expect(within(screen.getByLabelText('Earlier audit')).getAllByRole('option')[0]).toHaveTextContent(formatTime(base.createdAt, 'en'));
});

test('the audit of a proposed change is not compared', async () => {
  address.query = 'tab=compare';
  runApi({ [`GET ${w}/runs/run-1`]: { body: data.details({ proposal: 7 }) } });
  show(<RunScreen workspace="shop" run="run-1" />);
  expect(await screen.findByText(/did not look at a state of the branch/)).toBeInTheDocument();
});

test('the comparison waits for the end and says when there is nothing to compare', async () => {
  address.query = 'tab=compare';
  runApi({ [`GET ${w}/runs`]: { body: { items: [data.run()], nextCursor: null } } });
  show(<RunScreen workspace="shop" run="run-1" />);
  expect(await screen.findByText(/There is no earlier audit/)).toBeInTheDocument();
});

test('an audit without links and changes says so', async () => {
  address.query = 'tab=compare&base=run-0';
  runApi({ [`GET ${w}/runs`]: { body: { items: [], nextCursor: null } }, [`GET ${w}/runs/run-1/comparison/run-0`]: { body: data.comparison({ links: null, findings: [], onlyInBase: [] }) } });
  show(<RunScreen workspace="shop" run="run-1" />);
  expect(await screen.findByText('No finding changed.')).toBeInTheDocument();
  expect(screen.getByText(/before it had read the links/)).toBeInTheDocument();
});

test('findings that stayed open are named, and the rest is counted', async () => {
  address.query = 'tab=compare&base=run-0';
  const old = data.finding({ id: 'finding-3', title: 'An old one' }).finding;
  runApi({ [`GET ${w}/runs`]: { body: { items: [], nextCursor: null } }, [`GET ${w}/runs/run-1/comparison/run-0`]: { body: data.comparison({ remaining: { count: 51, first: [old] } }) } });
  show(<RunScreen workspace="shop" run="run-1" />);

  expect(await screen.findByRole('link', { name: 'An old one' })).toHaveAttribute('href', '/w/shop/findings/finding-3');
  expect(screen.getByRole('heading', { name: 'Findings still open: 51' })).toBeInTheDocument();
  expect(screen.getByText('The most severe ones are shown: 1.')).toBeInTheDocument();
});

test('a running audit is not compared', async () => {
  address.query = 'tab=compare';
  runApi({ [`GET ${w}/runs`]: { body: { items: [], nextCursor: null } } }, { status: 'running', finishedAt: null });
  show(<RunScreen workspace="shop" run="run-1" />);
  expect(await screen.findByText(/can be compared after it has ended/)).toBeInTheDocument();
});

test('only earlier audits of the same repositories can be the base', () => {
  const earlier = '2026-01-04T09:00:00Z';
  expect(comparable(data.run(), [data.run({ id: 'p', finishedAt: earlier, proposal: 7 }), data.run(), data.run({ id: 'a', finishedAt: earlier }), data.run({ id: 'b', finishedAt: earlier, repositories: ['other'] }), data.run({ id: 'c', finishedAt: null })]).map((item) => item.id)).toEqual(['a']);
});

test('a large graph has groups instead of a picture, and pages for the keyboard', async () => {
  address.path = '/w/shop/runs/run-1';
  address.query = 'tab=graph&page=2';
  const links = [...Array.from({ length: 60 }, (_, index) => data.link({ consumer: `web-${index}`, provider: 'hub' })), data.link({ consumer: 'alone', provider: 'other' })];
  runApi({ [`GET ${w}/runs/run-1/graph`]: { body: { links, cycles: [], impact: [] } } });
  const user = show(<RunScreen workspace="shop" run="run-1" />);

  expect(await screen.findByText(/too many repositories for a picture/)).toBeInTheDocument();
  expect(screen.getByText('51–61 of 61')).toBeInTheDocument();
  expect(within(screen.getAllByRole('table')[0]!).getAllByRole('row')).toHaveLength(12);
  const next = screen.getByRole('button', { name: 'Next page' });
  next.focus();
  await user.keyboard('{Enter}');
  expect(router.replace).not.toHaveBeenCalled();
  expect(next).toHaveFocus();
  screen.getByRole('button', { name: 'Previous page' }).focus();
  await user.keyboard('{Enter}');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs/run-1?tab=graph', { scroll: false });
  await user.selectOptions(screen.getByLabelText('Group'), 'alone and 1 more');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/runs/run-1?tab=graph&cluster=alone', { scroll: false });
});

test('a chosen group of a large graph has a picture', async () => {
  address.query = 'tab=graph&cluster=alone';
  const links = [...Array.from({ length: 60 }, (_, index) => data.link({ consumer: `web-${index}`, provider: 'hub' })), data.link({ consumer: 'alone', provider: 'other' })];
  runApi({ [`GET ${w}/runs/run-1/graph`]: { body: { links, cycles: [], impact: [] } } });
  show(<RunScreen workspace="shop" run="run-1" />);
  expect(await screen.findByText('1 of 61 links')).toBeInTheDocument();
  expect(screen.getByRole('img')).toBeInTheDocument();
});

test('groups join over any direction', () => {
  const pair = (consumer: string | null, provider: string | null) => data.link({ consumer, provider });
  expect(clusters([pair('a', 'b'), pair('c', 'd'), pair('x', 'y'), pair('d', 'b'), pair('lonely', null)])).toEqual([['a', 'b', 'c', 'd'], ['x', 'y']]);
});

test('calls of agents are listed one by one, with the reason of a failure', async () => {
  address.query = 'tab=usage&failed=true';
  const call = { id: 'c1', stage: 'verify', task: 'unit-7', provider: 'codex', model: null, prompt: 'verify', promptVersion: 3, startedAt: data.at, finishedAt: '2026-01-05T09:01:05Z', failure: 'timeout', inputTokens: null, outputTokens: 12 };
  const calls = runApi({ [`GET ${w}/runs/run-1/usage`]: { body: [] }, [`GET ${w}/runs/run-1/executions`]: { body: { items: [call, { ...call, id: 'c2', failure: null, model: 'm', finishedAt: null }], nextCursor: null } } });
  show(<RunScreen workspace="shop" run="run-1" />);

  const rows = cells(await screen.findByRole('table'));
  expect(rows[1]?.slice(1)).toEqual(['Independent check', 'unit-7', 'codex', 'verify 3', '0:01:05', 'unknown', '12', 'The agent did not finish in time.']);
  expect(rows[2]?.slice(5)).toEqual(['No end recorded', 'unknown', '12', 'unknown']);
  expect(calls.some((item) => item.path.endsWith('/executions?failed=true&limit=50'))).toBe(true);
});

test('an administrator reads the question and the answer of a call, others do not see them', async () => {
  address.query = 'tab=usage';
  const call = { id: 'c1', stage: 'verify', task: 'unit-7', provider: 'codex', model: null, prompt: 'verify', promptVersion: 3, startedAt: data.at, finishedAt: data.at, failure: 'malformed', inputTokens: null, outputTokens: 12, kept: true };
  const api = {
    [`GET ${w}/runs/run-1/usage`]: { body: [] }, [`GET ${w}/runs/run-1/executions`]: { body: { items: [call, { ...call, id: 'c2', kept: false }], nextCursor: null } },
    [`GET ${w}/runs/run-1/executions/c1/exchange`]: { body: { instructions: 'Check it.', evidence: '{"path":"a.cs"}', answer: '<img src=x onerror=alert(1)>', expiresAt: data.at } },
  };
  runApi(api);
  const user = show(<RunScreen workspace="shop" run="run-1" />, { role: 'admin' });

  // The second call was not kept, so there is nothing to open.
  await user.click(await screen.findByRole('button', { name: /^Show the question and the answer: .*unit-7$/ }));
  const dialog = await screen.findByRole('dialog', { name: 'Question and answer' });
  // A text of an agent stays a text.
  expect(await within(dialog).findByRole('region', { name: 'Answer of the agent' })).toHaveTextContent('<img src=x onerror=alert(1)>');
  expect(within(dialog).getByText(/"path": "a.cs"/)).toBeInTheDocument();
  await user.click(within(dialog).getByRole('button', { name: 'Close' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
});

test('an operator is not offered the question and the answer', async () => {
  address.query = 'tab=usage';
  const call = { id: 'c1', stage: 'verify', task: 'unit-7', provider: 'codex', model: null, prompt: 'verify', promptVersion: 3, startedAt: data.at, finishedAt: data.at, failure: null, inputTokens: null, outputTokens: 12, kept: true };
  runApi({ [`GET ${w}/runs/run-1/usage`]: { body: [] }, [`GET ${w}/runs/run-1/executions`]: { body: { items: [call], nextCursor: null } } });
  show(<RunScreen workspace="shop" run="run-1" />, { role: 'operator' });
  expect(await screen.findByText('codex')).toBeInTheDocument();
  expect(screen.queryByText('Question and answer')).not.toBeInTheDocument();
});

test('a report whose time is over is named and not offered', async () => {
  const details = data.details();
  stubApi({ [`GET ${w}/runs/run-1`]: { body: { ...details, reports: details.reports.map((item) => ({ ...item, removed: true })) } } });
  show(<RunScreen workspace="shop" run="run-1" />);
  expect(await screen.findByText(/The report files were removed/)).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: /Download/ })).not.toBeInTheDocument();
});

test('a filter is saved in this browser, chosen and deleted', async () => {
  address.path = '/w/shop/findings';
  address.query = 'severity=high&cursor=abc';
  stubApi({ [`GET ${w}`]: { body: data.workspace }, [`GET ${w}/findings`]: { body: { items: [], nextCursor: null } } });
  const user = show(<FindingsScreen workspace="shop" />);

  await user.click(screen.getByRole('button', { name: 'Save this filter' }));
  await user.type(screen.getByRole('textbox', { name: /Name/ }), ' Severe ');
  await user.click(screen.getByRole('button', { name: 'Save' }));
  const key = 'auditmesh.filters.findings.shop.tester';
  expect(JSON.parse(localStorage.getItem(key)!)).toEqual([{ name: 'Severe', query: 'severity=high' }]);
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

  const list = screen.getByLabelText('Saved filters');
  expect(list).toHaveDisplayValue('Severe');
  await user.selectOptions(list, '');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings', { scroll: false });
  await user.selectOptions(list, 'Severe');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/findings?severity=high', { scroll: false });
  await user.click(screen.getByRole('button', { name: 'Delete this filter' }));
  expect(localStorage.getItem(key)).toBe('[]');
  await act(async () => { window.dispatchEvent(new Event('storage')); });
  expect(screen.queryByLabelText('Saved filters')).not.toBeInTheDocument();
});

test('a browser that keeps nothing says so', async () => {
  address.path = '/w/shop/findings';
  address.query = 'severity=high';
  stubApi({ [`GET ${w}`]: { body: data.workspace }, [`GET ${w}/findings`]: { body: { items: [], nextCursor: null } } });
  const user = show(<FindingsScreen workspace="shop" />);
  const set = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('full'); });
  await user.click(screen.getByRole('button', { name: 'Save this filter' }));
  await user.type(screen.getByRole('textbox', { name: /Name/ }), 'x');
  await user.click(screen.getByRole('button', { name: 'Save' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('The browser did not keep it.');
  set.mockRestore();
});

test('damaged saved filters are left out', () => {
  expect(readFilters('{')).toEqual([]);
  expect(readFilters('{}')).toEqual([]);
  expect(readFilters('[1, null, {"name": "a"}, {"name": "b", "query": "c=1"}]')).toEqual([{ name: 'b', query: 'c=1' }]);
  expect(addFilter([{ name: 'b', query: '1' }], { name: 'b', query: '2' })).toEqual([{ name: 'b', query: '2' }]);
  expect(withoutPage('b=1&cursor=x&a=2')).toBe('a=2&b=1');
});
