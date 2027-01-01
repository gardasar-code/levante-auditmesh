// @vitest-environment node
import { expect, test, vi } from 'vitest';

import { en } from '@/i18n/en';
import { ru } from '@/i18n/ru';
import { createI18n, preferredLocale } from '@/i18n/settings';
import { filterLinks, layout, linkState } from '@/lib/graph';
import { partName } from '@/lib/parts';
import { request } from '@/lib/request';
import { canManageRuns, canTriage } from '@/lib/rights';
import { canCancel, canResume, isFinal, progress } from '@/lib/runs';
import { listAllTasks } from '@/lib/tasks';
import type { TaskView } from '@/lib/generated/model';

import { link } from './data';

type Tree = { [key: string]: string | Tree };

const keys = (tree: Tree, prefix = ''): string[] => Object.entries(tree).flatMap(([key, value]) => (typeof value === 'string' ? [prefix + key] : keys(value, `${prefix}${key}.`)));
const values = (tree: Tree): string[] => Object.values(tree).flatMap((value) => (typeof value === 'string' ? [value] : values(value)));

test('both dictionaries have the same keys and no empty text', () => {
  // Russian has more forms of a plural.
  const plural = /_(one|few|many|other)$/;
  const plain = (tree: Tree) => [...new Set(keys(tree).map((key) => key.replace(plural, '')))].sort();
  expect(plain(ru)).toEqual(plain(en));
  expect([...values(en), ...values(ru)].filter((text) => !text.trim())).toEqual([]);
});

test.each([['ru-RU,ru;q=0.9', 'ru'], ['de,ru;q=0.5', 'ru'], ['de', 'en'], [null, 'en']])('%s means the language %s', (header, expected) => {
  expect(preferredLocale(header)).toBe(expected);
});

test('rights grow with the role', () => {
  expect((['viewer', 'reviewer', 'operator', 'admin'] as const).map((role) => [canTriage(role), canManageRuns(role)])).toEqual([[false, false], [true, false], [true, true], [true, true]]);
});

test('only a waiting run is continued, a final one is not stopped', () => {
  expect([isFinal('partial'), canCancel('partial'), canResume('blocked'), canCancel('blocked'), canResume('running')]).toEqual([true, false, true, true, false]);
});

const task = (stage: TaskView['stage'], status: TaskView['status']): TaskView => ({ id: `${stage}${Math.random()}`, stage, key: '', status, attempts: 1, availableAt: '', deferReason: null, error: null });

test('progress counts failed tasks apart from finished ones', () => {
  expect(progress([task('repair', 'completed')], true).map((item) => [item.stage, item.done])).toEqual([['acquire', 0], ['repair', 1]]);
  const result = progress([task('acquire', 'completed'), task('analyze', 'completed'), task('analyze', 'failed'), task('analyze', 'queued' as TaskView['status'])]);
  expect(result.find((item) => item.stage === 'analyze')).toEqual({ stage: 'analyze', done: 1, failed: 1, total: 3 });
  expect(result.find((item) => item.stage === 'report')).toMatchObject({ total: 0 });
});

test('all pages of the tasks are read', async () => {
  const api = vi.fn(async (url: string) => Response.json(url.includes('cursor=two') ? { items: [task('plan', 'completed')], nextCursor: null } : { items: [task('acquire', 'completed')], nextCursor: 'two' }));
  vi.stubGlobal('fetch', api);
  expect((await listAllTasks('shop', 'run')).map((item) => item.stage)).toEqual(['acquire', 'plan']);
});

test('the state of a link is never better than what is known', () => {
  expect([link(), link({ type: 'nuget', version: 'consumerOlder' }), link({ type: 'kafka', version: 'consumerOlder' }), link({ strength: 'weak' }), link({ consumer: null }), link({ type: 'npm', version: 'unknown' as never })].map(linkState))
    .toEqual(['current', 'consumerOlder', 'current', 'weak', 'unknown', 'unknown']);
});

test('links are filtered by repository, side, type and state', () => {
  const links = [link({ consumer: 'web', provider: 'api' }), link({ consumer: 'api', provider: 'core', type: 'nuget', version: 'consumerOlder' }), link({ consumer: null, provider: 'api', type: 'kafka' })];
  const found = (filter: Parameters<typeof filterLinks>[1]) => filterLinks(links, filter).map((item) => links.indexOf(item));
  expect(found({})).toEqual([0, 1, 2]);
  expect(found({ repository: 'api' })).toEqual([0, 1, 2]);
  expect(found({ repository: 'api', side: 'consumer' })).toEqual([1]);
  expect(found({ repository: 'api', side: 'provider' })).toEqual([0, 2]);
  expect(found({ repository: 'api', type: 'nuget' })).toEqual([1]);
  expect(found({ state: 'unknown' })).toEqual([2]);
});

test('consumers stand left of providers, also when they depend on each other', () => {
  const { nodes, arrows } = layout([link({ consumer: 'web', provider: 'api' }), link({ consumer: 'web', provider: 'api', strength: 'weak' }), link({ consumer: 'api', provider: 'core' }), link({ consumer: null })]);
  expect(nodes).toEqual([{ id: 'api', column: 1, row: 0 }, { id: 'core', column: 2, row: 0 }, { id: 'web', column: 0, row: 0 }]);
  expect(arrows.find((arrow) => arrow.consumer === 'web')).toMatchObject({ count: 2, state: 'current' });

  const cycle = layout([link({ consumer: 'a', provider: 'b' }), link({ consumer: 'b', provider: 'a' })]);
  expect(cycle.nodes).toHaveLength(2);
  expect(Math.max(...cycle.nodes.map((node) => node.column))).toBeLessThan(2);
  expect(layout([])).toEqual({ nodes: [], arrows: [] });
});

test('an error of the API keeps its status and text, a missing answer is 0', async () => {
  vi.stubGlobal('fetch', async () => Response.json({ title: 'Wrong', detail: 'The cursor is not valid.' }, { status: 400 }));
  await expect(request('/x')).rejects.toMatchObject({ status: 400, message: 'The cursor is not valid.' });
  vi.stubGlobal('fetch', async () => new Response('<html>', { status: 502 }));
  await expect(request('/x')).rejects.toMatchObject({ status: 502, message: '' });
  vi.stubGlobal('fetch', async () => { throw new TypeError('network'); });
  await expect(request('/x')).rejects.toMatchObject({ status: 0 });
  const abort = new AbortController();
  abort.abort();
  await expect(request('/x', { signal: abort.signal })).rejects.toBeInstanceOf(TypeError);
});

test('steps have names and no keys', () => {
  const t = createI18n('en').t;
  const id = '01a2d1da-40c6-7237-b10a-040dce4d9a00';
  expect(['all', `finding/${id}`, id, 'orders-api/src#CSharp1/correctness'].map((key) => partName(key, t))).toEqual(['whole audit', 'known finding …4d9a00', 'statement …4d9a00', 'orders-api/src#CSharp1/correctness']);
});
