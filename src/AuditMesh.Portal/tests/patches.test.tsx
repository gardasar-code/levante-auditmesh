// @vitest-environment jsdom
import './navigation';

import { screen, waitFor, within } from '@testing-library/react';
import { beforeEach, expect, test, vi } from 'vitest';

import { PatchesSection } from '@/components/findings/PatchesSection';
import { Diff } from '@/components/design/Diff';
import { readDiff } from '@/lib/diff';
import type { FindingPatches, PatchView } from '@/lib/generated/model';

import * as data from './data';
import { type Answer, show, stubApi } from './render';

const w = '/api/v1/workspaces/shop';
const commit = 'a'.repeat(40);
const list = `GET ${w}/findings/finding-1/patches`;
const section = <PatchesSection workspace="shop" finding={data.finding().finding} />;

beforeEach(() => vi.clearAllMocks());

const patch = (changes: Partial<PatchView> = {}): PatchView => ({
  id: 'p1', findingId: 'finding-1', repository: 'orders-api', commit, runId: 'run-9', status: 'proposed', check: 'repaired', reason: 'The test of the defect fails without the patch and passes with it.', contentHash: 'hash',
  destination: 'github:api.github.com/example/orders', branch: 'auditmesh/repair-1', url: null, requestedBy: 'anna', createdAt: data.at, expiresAt: data.at, approvedBy: null, approvedAt: null, withdrawnBy: null, canBeApproved: true, ...changes,
});
const patches = (items: PatchView[] = [], changes: Partial<FindingPatches> = {}): Answer => ({ body: { problem: null, commit, destination: 'github:api.github.com/example/orders', items, ...changes } });
const change: Answer = { body: { patch: patch(), summary: 'Keeps only the last answer.', diff: '-old line\n+<b>new line</b>\n' } };

test('the page says why no repair can be asked for', async () => {
  stubApi({ [list]: patches([], { commit: null, destination: null, problem: 'The settings do not allow repairs for this repository.' }) });
  show(section, { locale: 'ru' });
  expect(await screen.findByText(/Попросить исправление сейчас нельзя\./)).toHaveTextContent('Настройки не разрешают исправления для этого репозитория.');
  expect(screen.queryByRole('button')).not.toBeInTheDocument();
});

test('whoever cannot ask for a repair learns who can', async () => {
  stubApi({ [list]: patches() });
  show(section, { role: 'reviewer' });
  expect(await screen.findByText(/Needed role: Operator or higher/)).toBeInTheDocument();
});

test('an operator asks for a repair of the commit on the screen and cannot allow it', async () => {
  let asked = false;
  const calls = stubApi({
    [list]: () => (asked ? patches([patch()]) : patches()) as { body: unknown },
    [`POST ${w}/findings/finding-1/patches`]: () => {
      asked = true;
      return { body: patch({ status: 'requested' }) };
    },
    [`GET ${w}/patches/p1`]: change,
  });
  const user = show(section, { role: 'operator' });

  await user.click(await screen.findByRole('button', { name: 'Ask for a repair' }));
  expect(await screen.findByText(/An administrator has to read this change/)).toBeInTheDocument();
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ commit });
  expect(screen.queryByRole('button', { name: 'Withdraw…' })).not.toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Show the change' }));
  expect(await screen.findByLabelText('Changed lines')).toHaveTextContent('+<b>new line</b>');
  expect(screen.queryByRole('button', { name: 'Allow and publish' })).not.toBeInTheDocument();

  const files: Blob[] = [];
  URL.createObjectURL = vi.fn((file: Blob) => `blob:${files.push(file)}`);
  URL.revokeObjectURL = vi.fn();
  const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
  await user.click(screen.getByRole('button', { name: 'Download as .patch' }));
  expect((click.mock.contexts[0] as HTMLAnchorElement).download).toBe('repair-p1.patch');
  expect(await files[0]!.text()).toContain('+<b>new line</b>');
});

test('an administrator allows exactly the change that was read', async () => {
  const calls = stubApi({ [list]: patches([patch()]), [`GET ${w}/patches/p1`]: change, [`POST ${w}/patches/p1/approve`]: { body: patch({ status: 'approved' }) } });
  const user = show(section);

  await user.click(await screen.findByRole('button', { name: 'Read and decide…' }));
  const dialog = screen.getByRole('dialog');
  expect(await within(dialog).findByText('Keeps only the last answer.')).toBeInTheDocument();
  expect(dialog).toHaveTextContent('a new branch in github:api.github.com/example/orders');
  await user.click(within(dialog).getByRole('button', { name: 'Allow and publish' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ contentHash: 'hash' });
});

test('a refused approval stays in the dialog', async () => {
  stubApi({ [list]: patches([patch()]), [`GET ${w}/patches/p1`]: change, [`POST ${w}/patches/p1/approve`]: { status: 409 } });
  const user = show(section);
  await user.click(await screen.findByRole('button', { name: 'Read and decide…' }));
  await within(screen.getByRole('dialog')).findByText('Keeps only the last answer.');
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Allow and publish' }));
  expect(await within(screen.getByRole('dialog')).findByText(/Somebody changed it/)).toBeInTheDocument();
});

test('a published change has a link and can be withdrawn', async () => {
  const calls = stubApi({
    [list]: patches([
      patch({ status: 'published', canBeApproved: false, approvedBy: 'anna', url: 'https://git.example/pull/1' }),
      patch({ id: 'p2', status: 'withdrawn', canBeApproved: false, withdrawnBy: 'boris', url: 'javascript:alert(1)', branch: 'auditmesh/repair-2' }),
    ], { problem: 'There is a published patch for this finding already.' }),
    [`POST ${w}/patches/p1/withdraw`]: { body: patch({ status: 'withdrawing' }) },
  });
  const user = show(section);

  expect(await screen.findByRole('link', { name: 'auditmesh/repair-1' })).toHaveAttribute('href', 'https://git.example/pull/1');
  expect(screen.queryByRole('link', { name: 'auditmesh/repair-2' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Ask for a repair' })).not.toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Withdraw…' }));
  const dialog = within(screen.getByRole('dialog'));
  await user.click(dialog.getByRole('button', { name: 'Withdraw' }));
  expect(calls.some((call) => call.method === 'POST')).toBe(false);
  await user.type(dialog.getByRole('textbox'), 'The owner repairs it.');
  await user.click(dialog.getByRole('button', { name: 'Withdraw' }));
  await waitFor(() => expect(calls.find((call) => call.path.endsWith('/p1/withdraw'))?.body).toEqual({ reason: 'The owner repairs it.' }));
});

test('a blocked change says why and can be tried again', async () => {
  const calls = stubApi({
    [list]: patches([patch({ status: 'blocked', canBeApproved: false, reason: 'The credential has no right to do this (403).' })]),
    [`POST ${w}/patches/p1/retry`]: { body: patch({ status: 'approved' }) },
  });
  const user = show(section, { locale: 'ru' });
  expect(await screen.findByText('У учётной записи нет на это права (403).')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Попробовать снова' }));
  await waitFor(() => expect(calls.some((call) => call.path.endsWith('/p1/retry'))).toBe(true));
});

test.each([
  ['notTested', /no test has shown the problem/],
  ['notProved', /the test does not show that the problem is repaired/],
  ['noPlace', /the settings name no place for it/],
  ['otherPlace', /another place for it now/],
  ['findingChanged', /the finding has changed/],
  ['anotherPublished', /another repair of this finding is published/],
  ['expired', /its time is over/],
] as const)('a change that nobody can allow says why: %s', async (obstacle, text) => {
  stubApi({ [list]: patches([patch({ canBeApproved: false, obstacle })]) });
  show(section);
  expect(await screen.findByText(text)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Show the change' })).toBeInTheDocument();
});

test('added and removed lines differ by more than the colour, whatever they begin with', () => {
  const text = '--- a/q.sql\n+++ b/q.sql\n@@ -1,3 +1,3 @@\n select 1\n--- old comment\n+++ new\n \n\\ No newline at end of file\n--- a/b.sql\n+++ b/b.sql\n@@ -1 +1 @@\n-x\n+y\n';
  expect(readDiff(text).map((line) => line.kind)).toEqual(['head', 'head', 'head', 'same', 'removed', 'added', 'same', 'head', 'head', 'head', 'head', 'removed', 'added']);
  show(<Diff label="Changed lines" text={text} />);
  const region = screen.getByRole('region', { name: 'Changed lines' });
  expect(region.textContent).toBe(text);
  expect([...region.querySelectorAll('ins')].map((line) => line.textContent)).toEqual(['+++ new\n', '+y\n']);
  expect([...region.querySelectorAll('del')].map((line) => line.textContent)).toEqual(['--- old comment\n', '-x\n']);
});
