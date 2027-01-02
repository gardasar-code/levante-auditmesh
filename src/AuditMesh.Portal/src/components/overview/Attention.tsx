'use client';

import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import { useTranslation } from 'react-i18next';

import { Section } from '@/components/design/Section';
import { useCaller } from '@/components/shell/CallerContext';
import { agentHealth } from '@/lib/agents';
import { useGetSystemState, useGetWorkspace, useListApprovals, useListProviders, useListPublications } from '@/lib/generated/api';
import type { OverviewView } from '@/lib/generated/model';
import { canAdminister, canManageRuns, canTriage } from '@/lib/rights';

const often = { refetchInterval: 30_000, retry: false } as const;

/** What a person has to do now, each with the page where it is done. When there is nothing, it says so. */
export function Attention({ workspace, overview }: Readonly<{ workspace: string; overview: OverviewView }>) {
  const { t } = useTranslation();
  const { role } = useCaller();
  const home = `/w/${workspace}`;
  const settings = useGetWorkspace(workspace);
  const providers = useListProviders({ query: { ...often, enabled: canManageRuns(role) } });
  const requests = useListApprovals(workspace, { waiting: true, limit: 50 }, { query: { ...often, enabled: canTriage(role) } });
  const state = useGetSystemState({ query: { ...often, enabled: canManageRuns(role) } });

  const publications = useListPublications(workspace, { limit: 50 }, { query: { ...often, enabled: canAdminister(role) } });

  const used = new Set(settings.data?.agents.map((item) => item.provider));
  const waiting = requests.data?.items.filter((item) => item.canDecide).length ?? 0;
  const plans = publications.data?.items.filter((item) => item.state === 'planned' && item.issues > 0).length ?? 0;
  const blocked = canManageRuns(role) ? (overview.runs.find((item) => item.status === 'blocked')?.count ?? 0) : 0;
  const repairs = canAdminister(role) ? (overview.repairsWaiting ?? 0) : 0;
  const ending = canTriage(role) ? (overview.decisionsEnding ?? 0) : 0;
  const incomplete = canManageRuns(role) ? overview.repositories.incomplete : 0;
  const items = [
    ...(blocked > 0 ? [[t('attention.blocked', { count: blocked }), `${home}/runs?status=blocked`] as const] : []),
    ...(waiting > 0 ? [[t('attention.approvals', { count: waiting }), `${home}/approvals`] as const] : []),
    ...(plans > 0 ? [[t('attention.plans', { count: plans }), `${home}/publications`] as const] : []),
    ...(repairs > 0 ? [[t('attention.repairs', { count: repairs }), `${home}/findings?status=all&repairWaiting=true`] as const] : []),
    ...(ending > 0 && overview.endingBefore ? [[t('attention.ending', { count: ending }), `${home}/findings?status=all&endsBefore=${encodeURIComponent(overview.endingBefore)}`] as const] : []),
    ...(incomplete > 0 ? [[t('attention.incomplete', { count: incomplete }), `${home}/repositories?coverage=incomplete`] as const] : []),
    ...(providers.data ?? []).filter((item) => used.has(item.id) && agentHealth(item) !== 'ready' && (agentHealth(item) !== 'off' || item.id === settings.data?.provider)).map((item) => [t('attention.agent', { agent: item.id, state: t(`status.agent.${agentHealth(item)}`) }), `${home}/system`] as const),
    // The first two lines say these with their numbers.
    ...(state.data?.alerts ?? []).filter((item) => item !== 'runsBlocked' && item !== 'agentPaused').map((item) => [t(`state.alert.${item}`), `${home}/system?tab=state`] as const),
  ];
  const asked = [settings, ...(canTriage(role) ? [requests] : []), ...(canManageRuns(role) ? [providers, state] : []), ...(canAdminister(role) ? [publications] : [])];
  if (items.length === 0) {
    if (asked.some((item) => item.isPending)) {
      return null;
    }

    // Silence would look the same as a part that could not be asked.
    const failed = asked.some((item) => item.isError);
    return (
      <Alert severity={failed ? 'warning' : 'success'}>
        {t(failed ? 'attention.unknown' : 'attention.nothing')}{' '}
        {canManageRuns(role) ? <Link component={NextLink} href={`${home}/system?tab=state`} color="inherit">{t('attention.state')}</Link> : null}
      </Alert>
    );
  }

  return (
    <Section title={t('attention.title')}>
      <Alert severity="warning">
        <Stack component="ul" spacing={1} sx={{ m: 0, paddingInlineStart: 4 }}>
          {items.map(([text, href]) => (
            <li key={text}>
              <Link component={NextLink} href={href} color="inherit">
                {text}
              </Link>
            </li>
          ))}
        </Stack>
      </Alert>
    </Section>
  );
}
