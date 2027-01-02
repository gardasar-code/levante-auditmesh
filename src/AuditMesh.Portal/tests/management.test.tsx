// @vitest-environment jsdom
import './navigation';

import { screen, waitFor, within } from '@testing-library/react';
import { beforeEach, expect, test, vi } from 'vitest';

import { ApprovalsScreen } from '@/components/approvals/ApprovalsScreen';
import { SchedulesScreen } from '@/components/schedules/SchedulesScreen';
import { Shell } from '@/components/shell/Shell';
import { formatBytes } from '@/components/system/StateTab';
import { trailLink, trailPeriod } from '@/lib/trail';
import { SystemScreen } from '@/components/system/SystemScreen';
import { approvalSnippet } from '@/lib/approval';
import { dayName, formatIn, readCron, toCron } from '@/lib/cron';
import type { AccessView, ApprovalView, ConnectionView, OfferedCapability, ProviderView, ScheduleDetails, SystemView } from '@/lib/generated/model';

import * as data from './data';
import { address, router, show, stubApi, type Answer, type Call } from './render';

const w = '/api/v1/workspaces/shop';
const next = ['2026-03-29T01:00:00Z', '2026-03-30T00:30:00Z'];

beforeEach(() => {
  vi.clearAllMocks();
  address.path = '/w/shop/schedules';
  address.query = '';
});

const schedule = (changes: Partial<ScheduleDetails['schedule']> = {}, more: Partial<ScheduleDetails> = {}): ScheduleDetails => ({
  schedule: { id: 'weekly', origin: 'operator', cron: '0 30 2 ? * MON', timeZone: 'Europe/Madrid', mode: 'full', group: null, repositories: ['orders-api'], active: true, paused: false, version: 3, ...changes },
  next, last: null, ...more,
});

const schedulesApi = (items: ScheduleDetails[], more: Record<string, Answer> = {}) => stubApi({
  [`GET ${w}`]: { body: { ...data.workspace, groups: [{ id: 'backend', repositories: ['orders-api'] }] } },
  [`GET ${w}/schedules`]: { body: items },
  [`GET ${w}/schedules/preview`]: { body: { next, cronValid: true, timeZoneValid: true, tooOften: false } },
  ...more,
});
const sent = (calls: Call[], method: string) => calls.filter((call) => call.method === method);

test.each([
  ['0 30 2 * * ?', { frequency: 'daily', time: '02:30', day: 'MON' }],
  ['0 5 14 ? * MON-FRI', { frequency: 'weekdays', time: '14:05', day: 'MON' }],
  ['0 0 9 ? * SUN', { frequency: 'weekly', time: '09:00', day: 'SUN' }],
] as const)('%s is a simple choice and becomes the same expression again', (cron, plan) => {
  expect(readCron(cron)).toEqual(plan);
  expect(toCron(plan)).toBe(cron);
});

test.each(['0 0/5 * * * ?', '0 61 2 * * ?', '0 0 24 * * ?', '30 0 2 * * ?', '0 0 2 1 * ?', '0 0 2 ? * MON-WED', ''])('"%s" stays an expression', (cron) => {
  expect(readCron(cron)).toBeNull();
});

test('a moment is shown with the clock and the offset of its place', () => {
  expect(formatIn('2026-03-28T01:30:00Z', 'en', 'Europe/Madrid')).toMatch(/02:30.*GMT\+1/);
  expect(formatIn('2026-03-30T00:30:00Z', 'en', 'Europe/Madrid')).toMatch(/02:30.*GMT\+2/);
  expect(formatIn('2026-03-30T00:30:00Z', 'en', 'No/Such')).toMatch(/12:30.*(GMT|UTC)/);
  expect([dayName('MON', 'en'), dayName('SUN', 'ru')]).toEqual(['Monday', 'воскресенье']);
  expect([formatBytes(0, 'en'), formatBytes(999, 'en'), formatBytes(1_500_000, 'en')]).toEqual(['0 byte', '999 byte', '1.5 MB']);
});

test('schedules say when, what, and who owns them', async () => {
  schedulesApi([
    schedule({}, { last: data.run({ status: 'partial', scheduleId: 'weekly' }) }),
    schedule({ id: 'nightly', origin: 'settings', cron: '0 0/30 1 * * ?', repositories: [], paused: true }, { next: [] }),
    schedule({ id: 'old', group: 'backend', repositories: [], active: false }, { next: [] }),
  ]);
  show(<SchedulesScreen workspace="shop" />, { role: 'operator' });

  const rows = within(await screen.findByRole('table')).getAllByRole('row').slice(1);
  expect(rows[0]).toHaveTextContent(/Monday at 02:30.*Europe\/Madrid.*03:00.*GMT\+2.*Full: orders-api.*Partial/);
  expect(rows[1]).toHaveTextContent(/from the settings file.*Paused.*0 0\/30 1.*None.*the whole workspace.*Not yet/);
  expect(rows[2]).toHaveTextContent(/Off.*backend/);
  expect(within(rows[1]!).queryByRole('button', { name: /Change|Delete/ })).not.toBeInTheDocument();
  expect(within(rows[2]!).queryByRole('button', { name: /Pause/ })).not.toBeInTheDocument();
});

test('missed moments say how many, why, and whether something makes up for them', async () => {
  schedulesApi([
    schedule({}, { missed: { count: 3, last: data.at, reason: 'notRunning' } }),
    schedule({ id: 'busy' }, { missed: { count: 1, last: data.at, reason: 'queueFull' } }),
    schedule({ id: 'kept' }),
  ]);
  show(<SchedulesScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText(/^3 moments were missed, the last one at .*One audit makes up for it\.$/)).toBeInTheDocument();
  expect(screen.getByText(/^1 moment was missed, at .*Nothing makes up for it\.$/)).toBeInTheDocument();
  expect(screen.getAllByText(/missed/)).toHaveLength(2);
});

test('a viewer sees schedules without commands', async () => {
  schedulesApi([schedule()]);
  show(<SchedulesScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByRole('table')).toBeInTheDocument();
  expect(screen.queryByRole('button')).not.toBeInTheDocument();
});

test('an operator pauses and deletes with the version that was read', async () => {
  const calls = schedulesApi([schedule()], { [`POST ${w}/schedules/weekly/pause`]: {}, [`DELETE ${w}/schedules/weekly`]: { status: 412 } });
  const user = show(<SchedulesScreen workspace="shop" />, { role: 'operator' });

  await user.click(await screen.findByRole('button', { name: 'Pause weekly' }));
  await waitFor(() => expect(sent(calls, 'POST')[0]?.body).toEqual({ paused: true, expectedVersion: 3 }));
  await user.click(screen.getByRole('button', { name: 'Delete weekly' }));
  expect(sent(calls, 'DELETE')).toHaveLength(0);
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));
  expect(await screen.findByText(/Somebody changed it/)).toBeInTheDocument();
  expect(sent(calls, 'DELETE')[0]?.path).toBe(`${w}/schedules/weekly?expectedVersion=3`);
});

test('a new schedule is tried before it is saved', async () => {
  const calls = schedulesApi([], { [`PUT ${w}/schedules/early`]: {} });
  const user = show(<SchedulesScreen workspace="shop" />, { role: 'operator' });
  expect(await screen.findByText(/There are no schedules/)).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Create a schedule' }));
  const dialog = within(await screen.findByRole('dialog'));
  const save = await dialog.findByRole('button', { name: 'Save' });
  expect(dialog.getByText(/^The agent .* does the work/)).toBeInTheDocument();
  await waitFor(() => expect(save).toBeEnabled());
  await user.click(save);
  expect(dialog.getByRole('textbox', { name: /Name/ })).toBeInvalid();
  expect(dialog.getByRole('textbox', { name: /Name/ })).toHaveFocus();

  await user.type(dialog.getByRole('textbox', { name: /Name/ }), 'Not good');
  expect(dialog.getByRole('textbox', { name: /Name/ })).toBeInvalid();
  await user.clear(dialog.getByRole('textbox', { name: /Name/ }));
  await user.type(dialog.getByRole('textbox', { name: /Name/ }), 'early');
  await user.selectOptions(dialog.getByLabelText('When'), 'weekly');
  await user.selectOptions(dialog.getByLabelText('Day'), 'Friday');
  await user.selectOptions(dialog.getByLabelText('What'), 'chosen repositories');
  expect(dialog.getByText('Choose at least one repository.')).toBeInTheDocument();
  await waitFor(() => expect(save).toBeEnabled());
  await user.click(save);
  expect(dialog.getAllByRole('checkbox')[0]).toHaveFocus();
  expect(sent(calls, 'PUT')).toHaveLength(0);
  await user.click(dialog.getByRole('checkbox', { name: 'orders-web' }));
  const zone = dialog.getByRole('combobox', { name: 'Time zone' });
  await user.clear(zone);
  await user.type(zone, 'Europe/Madr');
  await user.click(await screen.findByRole('option', { name: 'Europe/Madrid' }));
  expect(await dialog.findByText(/03:00.*GMT\+2/)).toBeInTheDocument();
  await waitFor(() => expect(save).toBeEnabled());
  await user.click(save);

  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  expect(sent(calls, 'PUT')[0]?.body).toEqual({ mode: 'incremental', cron: '0 0 2 ? * FRI', timeZone: 'Europe/Madrid', group: null, repositories: ['orders-web'], expectedVersion: null });
});

test.each([
  [{ next: [], cronValid: false, timeZoneValid: true, tooOften: false }, 'This is not a Quartz expression.'],
  [{ next: [], cronValid: true, timeZoneValid: false, tooOften: false }, 'The server does not know this time zone.'],
  [{ next, cronValid: true, timeZoneValid: true, tooOften: true }, 'Audits have to be at least 15 minutes apart.'],
  [{ next: [], cronValid: true, timeZoneValid: true, tooOften: false }, 'There is no such moment in the future.'],
])('an own expression with %j cannot be saved', async (preview, text) => {
  const calls = schedulesApi([schedule({ cron: '0 0/20 1 * * ?', group: 'backend', repositories: [] })], { [`GET ${w}/schedules/preview`]: { body: preview } });
  const user = show(<SchedulesScreen workspace="shop" />, { role: 'operator' });
  await user.click(await screen.findByRole('button', { name: 'Change weekly' }));

  expect((await screen.findAllByText(text)).length).toBeGreaterThan(0);
  expect(screen.getByLabelText('Quartz expression')).toHaveValue('0 0/20 1 * * ?');
  expect(screen.getByLabelText('What')).toHaveDisplayValue('group backend');
  await user.click(screen.getByRole('button', { name: 'Save' }));
  expect(screen.getByLabelText('Quartz expression')).toHaveFocus();
  expect(sent(calls, 'PUT')).toHaveLength(0);
});

const agent = (changes: Partial<ProviderView> = {}): ProviderView => ({
  id: 'codex', enabled: true, available: true, kind: 'program', gaps: ['modelNotReported'], limits: { maxConcurrent: 2, maxCallsPerDay: 500, maxTokensPerDay: 1_000_000 }, pause: null,
  capabilities: {
    version: '0.181.0',
    runtime: { policy: 'Manual', previous: '0.180.0', updating: null, events: [{ at: data.at, kind: 'activated', version: '0.181.0', detail: 'sha512-x' }, { at: data.at, kind: 'invented', version: null, detail: null }] },
  },
  today: { calls: 7, callsWithoutUsage: 2, reportedTokens: null, countedTokens: 90_000 }, ...changes,
});
const providers = '/api/v1/providers';

test('an agent shows its state, its use and what is not known about it', async () => {
  stubApi({ [`GET ${providers}`]: { body: [agent({ pause: { reason: 'quota', retryAt: data.at } }), agent({ id: 'claude', enabled: false, gaps: ['retryTimeUnknown'], available: false, capabilities: null, today: null }), agent({ id: 'fake', available: false, pause: null }), agent({ id: 'other', kind: 'api', gaps: [], limits: { contextTokens: 32_768 }, pause: { reason: 'unsupported', retryAt: null } })] } });
  show(<SystemScreen workspace="shop" />);

  const codex = within(await screen.findByRole('region', { name: 'codex' }));
  expect(codex.getByText(/The quota of the account is used up. The next try is at/)).toBeInTheDocument();
  expect(codex.getByText('7 of 500')).toBeInTheDocument();
  expect(codex.getByText(/Some calls have no report/)).toBeInTheDocument();
  expect(codex.getByText('invented')).toBeInTheDocument();
  expect(codex.getByText('It does not say which model answered.')).toBeInTheDocument();
  const claude = within(screen.getByRole('region', { name: 'claude' }));
  expect(claude.getByText('Not enabled')).toBeInTheDocument();
  expect(claude.getByText('It does not say when the limit of the account ends.')).toBeInTheDocument();
  expect(within(screen.getByRole('region', { name: 'fake' })).getByText('Does not work')).toBeInTheDocument();
  const other = within(screen.getByRole('region', { name: 'other' }));
  expect(other.getByText(/does not know the model.*The next call tries again/)).toBeInTheDocument();
  expect(other.getByText('API of a model server')).toBeInTheDocument();
  expect(other.getByText('32,768')).toBeInTheDocument();
  expect(other.queryByText('Limits of the provider')).not.toBeInTheDocument();
});

test('an administrator updates an agent and reads why the executor refused to return', async () => {
  const calls = stubApi({
    [`GET ${providers}`]: { body: [agent()] },
    [`POST ${providers}/codex/update`]: { status: 202, body: { provider: 'codex', version: '0.182.0' } },
    [`POST ${providers}/codex/rollback`]: { status: 409, body: { title: 'Conflict', detail: 'An update is running.' } },
  });
  const user = show(<SystemScreen workspace="shop" />);

  await user.click(await screen.findByRole('button', { name: 'Update codex' }));
  await user.type(screen.getByLabelText('Version'), ' 0.182.0 ');
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Update' }));
  expect(await screen.findByText(/The executor has the request/)).toBeInTheDocument();
  expect(sent(calls, 'POST')[0]?.body).toEqual({ version: '0.182.0' });

  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  await user.click(screen.getByRole('button', { name: 'Return codex to the version before' }));
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Return' }));
  expect(await screen.findByText(/The executor refused\./)).toHaveTextContent('An update is running.');
});

test.each([['viewer', ['Agents', 'Settings', 'Messages', 'Results of tools']], ['operator', ['Agents', 'Settings', 'State', 'Messages', 'Results of tools']]] as const)('a %s sees only these parts: %s', async (role, parts) => {
  address.query = 'tab=access';
  stubApi({ [`GET ${providers}`]: { body: [agent({ today: null })] } });
  show(<SystemScreen workspace="shop" />, { role });

  expect(await screen.findByText('Calls in a day, at most')).toBeInTheDocument();
  expect(screen.getAllByRole('tab').map((item) => item.textContent)).toEqual(parts);
  expect(screen.queryByRole('button')).not.toBeInTheDocument();
});

const offered = (changes: Partial<OfferedCapability> = {}): OfferedCapability => ({ name: 'get_schema', isTool: true, readOnly: true, digest: 'a'.repeat(64), description: 'Returns a schema.', approval: 'none', ...changes });
const connection = (changes: Partial<ConnectionView> = {}): ConnectionView => ({
  id: 'schemas', url: 'https://schemas.example.com/mcp', enabled: true, suspended: false, version: 4, hasCredential: true, maxCallsPerRun: 20,
  kind: 'schemas', serverVersion: null, license: null, approvedUntil: null, expired: false, repositories: [], sends: ['contract'],
  approved: [{ name: 'get_schema', isTool: true, digest: 'a'.repeat(64) }], calls: { received: 5, denied: 1, unavailable: 2, skipped: 0, lastAt: data.at }, ...changes,
});

test('a part of the system for administrators says so', async () => {
  address.query = 'tab=trail';
  stubApi({ [`GET ${providers}`]: { body: [] } });
  show(<SystemScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText('The part "Commands" is for administrators.')).toBeInTheDocument();
});

test('only what can be read is offered for approval, with quoted names', () => {
  const evil = 'x"\n  - tool: drop';
  expect(approvalSnippet([offered({ readOnly: false }), offered({ approval: 'approved' }), offered({ approval: 'missing' })])).toBeNull();
  const text = approvalSnippet([offered({ name: evil }), offered({ name: 's://{id}', isTool: false, approval: 'changed' })])!;
  expect(text.split('\n')).toHaveLength(7);
  expect(text).toContain(`- tool: ${JSON.stringify(evil)}`);
  expect(text).toContain('- resource: "s://{id}"');
});

test('what a server is told, and until when, is shown', async () => {
  address.query = 'tab=connections';
  stubApi({ [`GET ${w}/connections`]: { body: [connection({ id: 'index', kind: 'code', serverVersion: '2.1.0', license: 'Apache-2.0', approvedUntil: '2026-12-01', expired: true, repositories: ['orders-web'], sends: ['commit', 'directory'] })] } });
  show(<SystemScreen workspace="shop" />);

  const server = within(await screen.findByRole('region', { name: 'index' }));
  for (const text of ['Approval has ended', 'an index of the code', 'orders-web', 'commit, directory', '2.1.0', 'Apache-2.0', '2026-12-01']) {
    expect(server.getByText(text)).toBeInTheDocument();
  }
});

test('an administrator stops a server and checks what it offers', async () => {
  address.query = 'tab=connections';
  const calls = stubApi({
    [`GET ${w}/connections`]: { body: [connection(), connection({ id: 'other', enabled: false, suspended: true, hasCredential: false, calls: null, approved: [] })] },
    [`POST ${w}/connections/schemas/suspend`]: { body: {} },
    [`POST ${w}/connections/schemas/probe`]: { body: { at: data.at, problem: null, serverVersion: '2.0.0', offered: [offered({ approval: 'changed' }), offered({ name: 'drop', readOnly: false })] } },
    [`POST ${w}/connections/other/probe`]: { body: { at: data.at, problem: 'The server did not answer in time.', serverVersion: null, offered: [] } },
  });
  const user = show(<SystemScreen workspace="shop" />);

  const server = within(await screen.findByRole('region', { name: 'schemas' }));
  expect(server.getByText('answered: 5, denied: 1, no answer: 2, skipped: 0')).toBeInTheDocument();
  await user.click(server.getByRole('button', { name: 'Stop schemas' }));
  expect(sent(calls, 'POST')).toHaveLength(0);
  await user.click(within(await screen.findByRole('dialog', { name: 'Stop schemas?' })).getByRole('button', { name: 'Stop' }));
  await waitFor(() => expect(sent(calls, 'POST')[0]?.body).toEqual({ suspended: true, expectedVersion: 4 }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

  await user.click(server.getByRole('button', { name: 'Check schemas' }));
  expect(await server.findByText('Changed since the approval')).toBeInTheDocument();
  expect(server.getByText('Can change something: not possible')).toBeInTheDocument();
  await user.click(server.getByRole('button', { name: 'Copy' }));
  expect(await server.findByRole('button', { name: 'Copied' })).toBeInTheDocument();
  expect(await navigator.clipboard.readText()).toContain('- tool: "get_schema"');

  await user.click(screen.getByRole('button', { name: 'Check other' }));
  expect(await screen.findByText('The server did not answer in time.')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Allow again other' })).toBeInTheDocument();
});

test('a workspace without servers says it', async () => {
  address.query = 'tab=connections';
  stubApi({ [`GET ${w}/connections`]: { body: [] } });
  show(<SystemScreen workspace="shop" />);
  expect(await screen.findByText(/name no external server/)).toBeInTheDocument();
});

const state: SystemView = {
  at: data.at, schema: { current: true, last: '20260101_Initial', applied: 3 },
  queue: { waiting: 1200, later: 0, running: 1, lost: 0, oldestWaitingAt: data.at, blockedRuns: 0, deferredRuns: 0 },
  workers: [],
  scheduler: { triggers: 1, nextAt: data.at, late: false }, storage: { artifacts: 5, bytes: 1_500_000, freeBytes: 2e9, overdue: 0 }, dependencies: { pausedAgents: 0, failingServers: 0, stuckDeliveries: 0 }, alerts: [],
};

test('the state is a set of numbers', async () => {
  address.query = 'tab=state';
  stubApi({ 'GET /api/v1/system/state': { body: state } });
  show(<SystemScreen workspace="shop" />);
  expect(await screen.findByText('1,200')).toBeInTheDocument();
  expect(screen.getByText('1.5 MB')).toBeInTheDocument();
  expect(screen.getByText(/does not know whether there is a backup/)).toBeInTheDocument();
  expect(screen.queryByText(/does not answer/)).not.toBeInTheDocument();
});

test('a lost worker, a silent scheduler and a wrong schema are said in words', async () => {
  address.query = 'tab=state';
  stubApi({ 'GET /api/v1/system/state': { body: { ...state, schema: { current: false, last: null, applied: 0 }, queue: { ...state.queue, lost: 2, oldestWaitingAt: null }, scheduler: { triggers: 0, nextAt: null, late: true }, storage: { ...state.storage, freeBytes: null }, alerts: ['schemaWrong', 'schedulerLate', 'agentPaused', 'deliveryFailed'] } } });
  show(<SystemScreen workspace="shop" />);
  expect(await screen.findByText(/A worker does not answer/)).toBeInTheDocument();
  expect(screen.getByText(/A planned moment has passed/)).toBeInTheDocument();
  expect(screen.getByText(/does not fit this version/)).toBeInTheDocument();
  expect(screen.getByText(/Calls of an agent are held back/)).toBeInTheDocument();
  expect(screen.getByText(/could not be sent/)).toBeInTheDocument();
  expect(screen.getAllByText('unknown')).toHaveLength(2);
});

test('an alert leads to its cause, and one of the night is still seen', async () => {
  address.query = 'tab=state';
  const history = [{ alert: 'runsBlocked', beganAt: '2026-01-05T08:00:00Z', endedAt: null }, { alert: 'lowSpace', beganAt: '2026-01-05T01:00:00Z', endedAt: '2026-01-05T02:30:00Z' }];
  stubApi({ 'GET /api/v1/system/state': { body: { ...state, at: '2026-01-05T09:00:00Z', alerts: ['runsBlocked'], history } } });
  show(<SystemScreen workspace="shop" />, { role: 'operator' });
  expect(await screen.findByRole('link', { name: 'Show the cause' })).toHaveAttribute('href', '/w/shop/runs?status=blocked');
  const rows = within(screen.getByRole('table', { name: '' })).getAllByRole('row');
  expect(rows[1]).toHaveTextContent(/Audits needed an operator.*still goes on.*1:00:00/);
  expect(rows[2]).toHaveTextContent(/Little free space.*1:30:00/);
});

test('every process says whether it takes work', async () => {
  address.query = 'tab=state';
  const process = { version: '1.2.0', slots: 2, seenAt: data.at, problem: null, agrees: true, cache: null };
  stubApi({ 'GET /api/v1/system/state': { body: { ...state, workers: [{ ...process, name: 'a/1', cache: { mirrors: 3, bytes: 2_500_000, freeBytes: 9e9 } }, { ...process, name: 'b/1', agrees: false }, { ...process, name: 'c/1', problem: 'storageDifferent' }], alerts: ['workerRefused', 'workersDiffer'] } } });
  show(<SystemScreen workspace="shop" />);
  expect(await screen.findByRole('row', { name: /a\/1 1\.2\.0 2 .* Takes work$/ })).toBeInTheDocument();
  expect(screen.getByText('2.5 MB, free: 9 GB')).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /b\/1 .* differs from the newest process/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /c\/1 .* does not see the evidence files/ })).toBeInTheDocument();
  expect(screen.getByText(/runs but takes no work/)).toBeInTheDocument();
  expect(screen.getByText(/different versions or different common limits/)).toBeInTheDocument();
});

test('refused commands can be found', async () => {
  address.path = '/w/shop/system';
  address.query = 'tab=trail&outcome=denied&cursor=9';
  const calls = stubApi({ 'GET /api/v1/system/audit-trail': { body: { items: [{ id: 1, at: data.at, actor: 'viewer', channel: 'mcp', command: 'run.start', subject: 'shop', outcome: 'denied', detail: 'incremental', reference: null }], nextCursor: null } } });
  const user = show(<SystemScreen workspace="shop" />);

  expect(await screen.findByRole('row', { name: /viewer run\.start changes only shop MCP Denied/ })).toBeInTheDocument();
  expect(calls[0]?.path).toContain('outcome=denied');
  await user.type(screen.getByLabelText('Who'), ' view ');
  await user.click(screen.getByRole('button', { name: 'Search' }));
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/system?tab=trail&outcome=denied&actor=view', { scroll: false });
  await user.selectOptions(screen.getByLabelText('Channel'), 'mcp');
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/system?tab=trail&outcome=denied&channel=mcp', { scroll: false });
  await user.selectOptions(screen.getByLabelText('Result'), '');
  await user.click(screen.getByRole('tab', { name: 'Agents' }));
  expect(router.replace).toHaveBeenLastCalledWith('/w/shop/system', { scroll: false });
});

test('an empty list of commands says it', async () => {
  address.query = 'tab=trail';
  stubApi({ 'GET /api/v1/system/audit-trail': { body: { items: [], nextCursor: null } } });
  show(<SystemScreen workspace="shop" />, { locale: 'ru' });
  expect(await screen.findByText('Нет команд с такими фильтрами.')).toBeInTheDocument();
});

test('access is shown with its limits', async () => {
  address.query = 'tab=access';
  const access: AccessView = {
    principals: [
      { name: 'ci', kind: 'token', role: 'operator', expiresAt: data.at, grants: [{ workspace: 'shop', repositories: ['orders-api'] }], mcpTools: ['start_audit', 'cancel_audit'], approvalTools: ['start_audit'] },
      { name: 'person', kind: 'oAuth', role: 'viewer', expiresAt: null, grants: [{ workspace: 'shop', repositories: [] }], mcpTools: [], approvalTools: [] },
    ],
    mcp: { path: '/mcp', allowWriteTools: true, requestsPerMinute: 300, maxResultBytes: 1_000_000, authority: null },
  };
  stubApi({ 'GET /api/v1/system/access': { body: access } });
  show(<SystemScreen workspace="shop" />);
  expect(await screen.findByRole('row', { name: /ci Token Operator shop: orders-api .* start_audit \(with approval\), cancel_audit/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /person OAuth Viewer shop Never None/ })).toBeInTheDocument();
  expect(screen.getByText('allowed for those who have them in the list')).toBeInTheDocument();
});

const request = (changes: Partial<ApprovalView> = {}): ApprovalView => ({
  id: 'r1', requester: 'editor', command: 'run.start', subject: 'shop', content: '{ "mode": "full", "repositories": ["orders-api"] }', status: 'waiting', requestedAt: data.at, expiresAt: data.at, decidedBy: null, decidedAt: null, canDecide: true, ...changes,
});

test('a person reads a request of a program and decides', async () => {
  const calls = stubApi({ [`GET ${w}/approvals`]: { body: { items: [request(), request({ id: 'r2', command: 'schedule.save', canDecide: false })], nextCursor: null } }, [`POST ${w}/approvals/r1/decision`]: { body: request({ status: 'approved' }) } });
  const user = show(<ApprovalsScreen workspace="shop" />);

  const rows = within(await screen.findByRole('table')).getAllByRole('row').slice(1);
  expect(rows[0]).toHaveTextContent(/editor.*Start an audit.*"mode": "full".*orders-api.*Waiting/);
  expect(rows[1]).toHaveTextContent(/schedule.save/);
  expect(within(rows[1]!).queryByRole('button')).not.toBeInTheDocument();
  expect(calls[0]?.path).toContain('waiting=true');

  await user.click(screen.getByRole('button', { name: 'Approve: Start an audit, editor, number r1' }));
  await waitFor(() => expect(sent(calls, 'POST')[0]?.body).toEqual({ approved: true }));
  expect(sent(calls, 'POST')[0]?.headers.get('idempotency-key')).toBeTruthy();
  // The button goes away with the request, so the focus goes to what happened.
  const message = await screen.findByText(/It is done when the program repeats its request/);
  await waitFor(() => expect(message.closest('[tabindex="-1"]')).toHaveFocus());
});

test('a used request leads to what it has made', async () => {
  address.query = 'show=all';
  const id = '00000000-0000-0000-0000-0000abcd1234';
  stubApi({ [`GET ${w}/approvals`]: { body: { items: [request({ id, status: 'used', reference: 'run-9', canDecide: false }), request({ id: 'r2', status: 'refused', canDecide: false })], nextCursor: null } } });
  show(<ApprovalsScreen workspace="shop" />);
  expect(await screen.findByRole('link', { name: 'Show the result of the request abcd1234' })).toHaveAttribute('href', '/w/shop/runs/run-9');
  expect(screen.getAllByRole('link', { name: /^Show the result/ })).toHaveLength(1);
});

test('a refusal that comes too late says it, and the history has the deciders', async () => {
  const calls = stubApi({ [`GET ${w}/approvals`]: { body: { items: [request(), request({ id: 'r2', status: 'refused', decidedBy: 'anna', canDecide: false, reason: 'Too early.' })], nextCursor: null } }, [`POST ${w}/approvals/r1/decision`]: { status: 403 } });
  address.query = 'show=all';
  const user = show(<ApprovalsScreen workspace="shop" />);

  expect(await screen.findByRole('row', { name: /Refused anna Reason: Too early\./ })).toBeInTheDocument();
  expect(calls[0]?.path).toContain('waiting=false');
  await user.click(screen.getByRole('button', { name: /^Refuse/ }));
  const dialog = within(screen.getByRole('dialog', { name: 'Refuse this request?' }));
  await user.click(dialog.getByRole('button', { name: 'Refuse the request' }));
  expect(await dialog.findByText('Your role does not allow this.')).toBeInTheDocument();
  expect(sent(calls, 'POST')[0]?.body).toEqual({ approved: false, reason: null });
});

test('a refusal takes the words of the person along', async () => {
  const calls = stubApi({ [`GET ${w}/approvals`]: { body: { items: [request()], nextCursor: null } }, [`POST ${w}/approvals/r1/decision`]: { body: request({ status: 'refused' }) } });
  const user = show(<ApprovalsScreen workspace="shop" />);
  await user.click(await screen.findByRole('button', { name: /^Refuse/ }));
  await user.type(screen.getByRole('textbox', { name: 'Reason' }), ' Ask for one repository. ');
  await user.click(screen.getByRole('button', { name: 'Refuse the request' }));
  const message = await screen.findByText(/The program learns it/);
  expect(sent(calls, 'POST')[0]?.body).toEqual({ approved: false, reason: 'Ask for one repository.' });
  await waitFor(() => expect(message.closest('[tabindex="-1"]')).toHaveFocus());
});

test.each([['', 'Ничто не ждёт решения.'], ['show=all', 'Программы ещё ни о чём не спрашивали.']])('an empty list with "%s" says it', async (query, text) => {
  address.query = query;
  stubApi({ [`GET ${w}/approvals`]: { body: { items: [], nextCursor: null } } });
  show(<ApprovalsScreen workspace="shop" />, { locale: 'ru' });
  expect(await screen.findByText(text)).toBeInTheDocument();
});

test('the menu leads to the new sections', () => {
  show(<Shell caller={data.caller('viewer')}>x</Shell>);
  expect(screen.getByRole('link', { name: 'Schedules' })).toHaveAttribute('aria-current', 'page');
  expect(screen.getByRole('link', { name: 'System' })).toHaveAttribute('href', '/w/shop/system');
});

test('a command leads to what it has made', async () => {
  address.query = 'tab=trail&from=2026-12-30&to=2026-12-31';
  const entry = { at: data.at, actor: 'operator', channel: 'rest', outcome: 'accepted' };
  const calls = stubApi({
    'GET /api/v1/system/audit-trail': {
      body: {
        items: [
          { ...entry, id: 2, command: 'run.start', subject: 'shop', detail: 'full', reference: 'r1' },
          { ...entry, id: 1, command: 'finding.triage', subject: 'shop/f1', detail: 'acceptedRisk', reference: null },
        ],
        nextCursor: null,
      },
    },
  });
  show(<SystemScreen workspace="shop" />);

  expect(await screen.findByRole('link', { name: 'shop' })).toHaveAttribute('href', '/w/shop/runs/r1');
  expect(screen.getByRole('link', { name: 'shop/f1' })).toHaveAttribute('href', '/w/shop/findings/f1');
  expect(screen.getByRole('cell', { name: 'risk accepted' })).toBeInTheDocument();
  const asked = new URL(calls[0]!.path, 'http://portal').searchParams;
  expect(Date.parse(asked.get('to')!) - Date.parse(asked.get('from')!)).toBe(2 * 24 * 3600 * 1000);
});

test.each([
  ['run.cancel', 'shop/r1', null, '/w/shop/runs/r1'],
  ['run.start', 'shop', null, null],
  ['finding.recheck', 'shop/f1', 'r2', '/w/shop/runs/r2'],
  ['patch.request', 'shop/f1', 'f1', '/w/shop/findings/f1'],
  ['patch.approve', 'shop/p1', 'f1', '/w/shop/findings/f1'],
  ['patch.approve', 'shop/p1', null, null],
  ['publication.prepare', 'shop/tracker', 'u1', '/w/shop/publications/u1'],
  ['publication.approve', 'shop/u1', 'u1', '/w/shop/publications/u1'],
  ['schedule.save', 'shop/nightly', null, '/w/shop/schedules'],
  ['connection.probe', 'shop/schemas', null, '/w/shop/system?tab=connections'],
  ['alerts.import', 'shop/orders/ci', null, '/w/shop/system?tab=alerts'],
  ['approval.decide', 'shop/a1', null, '/w/shop/approvals'],
  ['provider.update', 'provider:codex', null, null],
])('%s of %s with the result %s leads to %s', (command, subject, reference, expected) => {
  expect(trailLink({ command, subject, reference })).toBe(expected);
});

test('a day that is none is not asked for', () => {
  expect(trailPeriod('yesterday', '2026-13-45')).toEqual({});
});

test('messages to other systems show whether they arrived', async () => {
  address.query = 'tab=notifications';
  const message = { target: 'team-chat', createdAt: data.at, attempts: 1, reason: null, finishedAt: data.at };
  stubApi({ 'GET /api/v1/workspaces/shop/notifications': { body: { items: [{ ...message, id: '2', event: 'auditFinished', status: 'sent' }, { ...message, id: '1', event: 'auditStuck', status: 'failed', attempts: 8, reason: 'The receiver did not answer in time.' }], nextCursor: null } } });
  show(<SystemScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByRole('row', { name: /audit has ended team-chat Sent 1/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /audit needs a person team-chat Failed 8 .*did not answer in time/ })).toBeInTheDocument();
});

test('whoever sees a part of the workspace learns why there are no messages', async () => {
  address.query = 'tab=notifications';
  stubApi({ 'GET /api/v1/workspaces/shop/notifications': { status: 404, body: { title: 'Not found' } } });
  show(<SystemScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText(/access to the whole workspace/)).toBeInTheDocument();
});

test('a refused file of a tool says why', async () => {
  address.query = 'tab=alerts';
  const file = { repository: 'orders', source: 'ci', commit: 'c'.repeat(40), toolVersion: '1.2', createdBy: 'build-bot', createdAt: data.at, duplicates: 0, ignored: 0, unusable: 0 };
  stubApi({
    'GET /api/v1/workspaces/shop/alerts': {
      body: {
        items: [
          { ...file, id: '2', tool: 'Semgrep', status: 'accepted', reason: null, total: 5, kept: 3, duplicates: 2 },
          { ...file, id: '1', tool: 'Other', status: 'rejected', reason: 'The settings do not approve this tool.', total: 4, kept: 0 },
        ],
        nextCursor: null,
      },
    },
  });
  show(<SystemScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByRole('row', { name: /Semgrep 1\.2 .*Accepted 3 of 5 repeated: 2.* build-bot \(ci\)/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /Other 1\.2 .*Refused.*do not approve this tool/ })).toBeInTheDocument();
});

test('the settings say what the next audit works with', async () => {
  address.query = 'tab=settings';
  stubApi({
    'GET /api/v1/workspaces/shop/settings': {
      body: {
        agent: { provider: 'codex', model: null }, verification: { provider: 'claude', model: 'opus' }, profileAgents: [{ profile: 'security', agent: { provider: 'claude', model: null } }], evidenceDays: 180, exchangeDays: 0,
        limits: { maxUnits: 40, maxFileBytes: 262_144, maxUnitBytes: 409_600, maxFiles: 20_000, maxCalls: 300, maxTokens: 3_000_000 },
        repositories: [
          { id: 'orders', branch: 'main', profiles: ['correctness', 'house-rules'], exclude: ['**/generated/**'], tests: 'xunit', repairs: true, publishesRepairs: false },
          { id: 'billing', branch: 'main', profiles: ['security'], exclude: [], tests: null, repairs: false, publishesRepairs: false },
        ],
        alertSources: [{ id: 'ci', enabled: true, repositories: ['orders'], tools: ['Semgrep'] }],
        notifications: [{ id: 'team-chat', enabled: false, events: ['auditStuck'], repositories: [] }],
        webhooks: [{ id: 'pushes', kind: 'gitHub', enabled: true, repository: 'orders', events: ['push'], forks: true, maxRunsPerDay: 20 }],
      },
    },
  });
  show(<SystemScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByRole('row', { name: /orders, main Correctness, house-rules \*\*\/generated\/\*\* xunit written, only to read/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /billing, main Security nothing not allowed: its code is never run not allowed/ })).toBeInTheDocument();
  expect(screen.getByText('3,000,000')).toBeInTheDocument();
  expect(screen.getByText('256 KB')).toBeInTheDocument();
  expect(screen.getByText('claude, opus')).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /team-chat messages to others off audit needs a person all/ })).toBeInTheDocument();
  expect(screen.getByRole('row', { name: /pushes events of a git server on new commits, audits in a day, at most: 20, also from copies of the project orders/ })).toBeInTheDocument();
});
