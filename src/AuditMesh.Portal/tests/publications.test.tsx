// @vitest-environment jsdom
import './navigation';

import { screen, waitFor, within } from '@testing-library/react';
import { beforeEach, expect, test, vi } from 'vitest';

import { IssuesSection } from '@/components/findings/IssuesSection';
import { PublicationScreen } from '@/components/publications/PublicationScreen';
import { PublicationsScreen } from '@/components/publications/PublicationsScreen';
import type { DeliveryView, IssueLinkView, PlannedIssue, PublicationDetails, PublicationView, PublishTargetView } from '@/lib/generated/model';

import * as data from './data';
import { address, router, show, stubApi } from './render';

const w = '/api/v1/workspaces/shop';

beforeEach(() => {
  vi.clearAllMocks();
  address.path = '/w/shop/publications';
  address.query = '';
});

const target: PublishTargetView = { id: 'team', kind: 'gitHub', enabled: true, destination: 'github:api.github.com/example/orders', repositories: ['orders-api'], minSeverity: 'medium', labels: ['audit'] };
const planned = (changes: Partial<PlannedIssue> = {}): PlannedIssue => ({
  findingId: 'finding-1', findingVersion: 1, action: 'create', issue: { title: 'Stock is lost', body: '- **Cause:** <b>two</b> requests', labels: ['audit'], closed: false, hash: 'x' }, ...changes,
});
const plan = (changes: Partial<PublicationView> = {}): PublicationView => ({
  id: 'p1', target: 'team', destination: target.destination, state: 'planned', contentHash: 'hash', issues: [planned()], skipped: [], remaining: 0,
  createdBy: 'anna', createdAt: data.at, expiresAt: data.at, approvedBy: null, approvedAt: null, ...changes,
});
const delivery = (changes: Partial<DeliveryView> = {}): DeliveryView => ({ id: 'd1', findingId: 'finding-1', status: 'blocked', attempts: 1, availableAt: data.at, reason: 'The credential has no right to do this (403).', finishedAt: data.at, ...changes });
const details = (publication: Partial<PublicationView> = {}, deliveries: DeliveryView[] = []): PublicationDetails => ({ publication: plan(publication), deliveries });
const link = (changes: Partial<IssueLinkView> = {}): IssueLinkView => ({ destination: 'github:x', externalId: '7', url: 'https://tracker.example/7', closed: false, missing: false, updatedAt: data.at, checkedAt: data.at, ...changes });

test('a plan is made for a tracker and opened', async () => {
  const calls = stubApi({
    [`GET ${w}/publish-targets`]: { body: [target] },
    [`GET ${w}/publications`]: { body: { items: [{ ...plan(), issues: 3 }], nextCursor: null } },
    [`POST ${w}/publications`]: { body: plan() },
  });
  const user = show(<PublicationsScreen workspace="shop" />, { role: 'reviewer' });

  expect(await screen.findByRole('row', { name: /Waits for approval anna/ })).toHaveTextContent('3');
  await user.click(await screen.findByRole('button', { name: 'Make a plan for team' }));
  await waitFor(() => expect(router.push).toHaveBeenCalledWith('/w/shop/publications/p1'));
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ target: 'team', findings: [] });
});

test('without trackers and rights the page explains itself', async () => {
  stubApi({ [`GET ${w}/publish-targets`]: { body: [] }, [`GET ${w}/publications`]: { body: { items: [], nextCursor: null } } });
  show(<PublicationsScreen workspace="shop" />, { role: 'viewer' });
  expect(await screen.findByText(/name no tracker/)).toBeInTheDocument();
  expect(await screen.findByText('There are no plans yet.')).toBeInTheDocument();
});

test('an administrator reads the texts and sends exactly these', async () => {
  let approved = false;
  const calls = stubApi({
    [`GET ${w}/publications/p1`]: () => ({ body: approved ? details({ state: 'approved', approvedBy: 'tester' }, [delivery({ status: 'sent', reason: null })]) : details({ remaining: 2 }) }),
    [`POST ${w}/publications/p1/approve`]: () => {
      approved = true;
      return { body: plan() };
    },
  });
  const user = show(<PublicationScreen workspace="shop" publication="p1" />);

  const text = await screen.findByRole('article', { name: 'Stock is lost' });
  expect(text).toHaveTextContent('- **Cause:** <b>two</b> requests');
  expect(screen.getByText('2 more findings wait for the next plan.')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Approve…' }));
  expect(calls.some((call) => call.method === 'POST')).toBe(false);
  const dialog = screen.getByRole('dialog');
  expect(dialog).toHaveTextContent('1 issue goes to github:api.github.com/example/orders.');
  await user.click(within(dialog).getByRole('button', { name: 'Send' }));

  expect(await screen.findByRole('row', { name: /Stock is lost Sent/ })).toBeInTheDocument();
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ contentHash: 'hash' });
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
});

test('a refused approval stays in the dialog, and others cannot approve', async () => {
  stubApi({ [`GET ${w}/publications/p1`]: { body: details() }, [`POST ${w}/publications/p1/approve`]: { status: 409 } });
  const user = show(<PublicationScreen workspace="shop" publication="p1" />);
  await user.click(await screen.findByRole('button', { name: 'Approve…' }));
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Send' }));
  expect(await within(screen.getByRole('dialog')).findByText(/Somebody changed it/)).toBeInTheDocument();
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }));
});

test('a reviewer drops a plan with a reason', async () => {
  let refused = false;
  const calls = stubApi({
    [`GET ${w}/publications/p1`]: () => ({ body: details(refused ? { state: 'refused', refusedBy: 'tester', refusalReason: 'The team knows it.' } : {}) }),
    [`POST ${w}/publications/p1/refuse`]: () => {
      refused = true;
      return { body: plan() };
    },
  });
  const user = show(<PublicationScreen workspace="shop" publication="p1" />, { role: 'reviewer' });
  await user.click(await screen.findByRole('button', { name: 'Do not send…' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Drop this plan?' }));
  await user.click(dialog.getByRole('button', { name: 'Drop the plan' }));
  expect(dialog.getByText('Enter a reason.')).toBeInTheDocument();
  expect(calls.some((call) => call.method === 'POST')).toBe(false);
  await user.type(dialog.getByRole('textbox'), ' The team knows it. ');
  await user.click(dialog.getByRole('button', { name: 'Drop the plan' }));

  expect(await screen.findByText('The team knows it.')).toBeInTheDocument();
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ reason: 'The team knows it.' });
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  expect(screen.queryByRole('button', { name: 'Do not send…' })).not.toBeInTheDocument();
});

test.each([['https://tracker.example/7', 1], ['javascript:alert(1)', 0], [null, 0]])('a sent issue with the address %s has %i links', async (url, links) => {
  stubApi({ [`GET ${w}/publications/p1`]: { body: details({ state: 'approved' }, [delivery({ status: 'sent', reason: null, url })]) } });
  show(<PublicationScreen workspace="shop" publication="p1" />);
  expect(await screen.findByRole('row', { name: /Stock is lost Sent/ })).toBeInTheDocument();
  expect(screen.queryAllByRole('link', { name: 'Stock is lost' })).toHaveLength(links);
});

test('an operator sees who has to approve', async () => {
  stubApi({ [`GET ${w}/publications/p1`]: { body: details() } });
  show(<PublicationScreen workspace="shop" publication="p1" />, { role: 'operator' });
  expect(await screen.findByText('An administrator has to approve this plan.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Approve…' })).not.toBeInTheDocument();
});

test('a missing right is named and the issue can be sent again', async () => {
  const calls = stubApi({
    [`GET ${w}/publications/p1`]: { body: details({ state: 'approved', approvedBy: 'anna' }, [delivery(), delivery({ id: 'd2', findingId: 'other', status: 'pending', reason: null, finishedAt: null })]) },
    [`POST ${w}/publications/p1/deliveries/d1/retry`]: { body: delivery({ status: 'pending' }) },
  });
  const user = show(<PublicationScreen workspace="shop" publication="p1" />);
  expect(await screen.findByText('The credential has no right to do this (403).')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Send again: Stock is lost' }));
  await waitFor(() => expect(calls.some((call) => call.path.endsWith('/d1/retry'))).toBe(true));
});

test('a finding shows its issues as they are in the tracker', async () => {
  stubApi({
    [`GET ${w}/publish-targets`]: { body: [{ ...target, repositories: data.finding().finding.repositories }, { ...target, id: 'other', repositories: ['somewhere-else'] }] },
    [`GET ${w}/findings/finding-1/issues`]: { body: [link(), link({ destination: 'a', closed: true }), link({ destination: 'b', missing: true }), link({ destination: 'c', url: 'javascript:alert(1)' })] },
    [`POST ${w}/publications`]: { body: plan({ issues: [], skipped: [{ findingId: 'finding-1', reason: 'Nothing has changed since the last publication.' }] }) },
  });
  const user = show(<IssuesSection workspace="shop" finding={data.finding().finding} />);

  expect(await screen.findByRole('link', { name: 'github:x, number 7' })).toHaveAttribute('href', 'https://tracker.example/7');
  expect(screen.getByText(/although the finding still needs work/)).toBeInTheDocument();
  expect(screen.getByText('removed from the tracker')).toBeInTheDocument();
  expect(screen.getAllByRole('link').filter((item) => item.textContent?.startsWith('c,'))).toEqual([]);
  expect(screen.queryByRole('button', { name: 'Make a plan for other' })).not.toBeInTheDocument();
  await user.click(await screen.findByRole('button', { name: 'Make a plan for team' }));
  expect(await screen.findByText('Nothing has changed since the last publication.')).toBeInTheDocument();
  expect(router.push).not.toHaveBeenCalled();
});
