'use client';

import { useState } from 'react';
import NextLink from 'next/link';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { NeedsRole } from '@/components/design/NeedsRole';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { readSince, Since } from '@/components/design/Since';
import { SavedFilters } from '@/components/design/SavedFilters';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime, Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useCaller } from '@/components/shell/CallerContext';
import { useGetWorkspace, useListRuns } from '@/lib/generated/api';
import { RunStatus } from '@/lib/generated/model';
import { canManageRuns } from '@/lib/rights';
import { isFinal, startedBy } from '@/lib/runs';

import { StartRunDialog } from './StartRunDialog';

export function RunsScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const caller = useCaller();
  const { params, change } = useQueryParams();
  const settings = useGetWorkspace(workspace);
  const status = Object.values(RunStatus).find((item) => item === params.get('status'));
  const repository = params.get('repository') ?? '';
  const since = readSince(params, 'since');
  const [starting, setStarting] = useState(false);
  const runs = useListRuns(workspace, { status, repository: repository || undefined, since, cursor: params.get('cursor') ?? undefined, limit: 25 }, {
    query: { refetchInterval: (query) => (query.state.data?.items.some((run) => !isFinal(run.status)) ? 3_000 : 30_000) },
  });

  return (
    <Stack spacing={4}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', gap: 4, flexWrap: 'wrap' }}>
        <Typography variant="h1">{t('runs.title')}</Typography>
        {canManageRuns(caller.role) ? (
          <Button variant="contained" onClick={() => setStarting(true)}>
            {t('runs.start')}
          </Button>
        ) : null}
      </Stack>
      {canManageRuns(caller.role) ? null : <NeedsRole role="operator">{t('runs.startNeeds')}</NeedsRole>}
      <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
        <Filter
          id="status"
          label={t('runs.status')}
          value={status ?? ''}
          onChange={(value) => change({ status: value, cursor: null })}
          options={[['', t('common.all')], ...Object.values(RunStatus).map((item) => [item, t(`status.run.${item}`)] as const)]}
        />
        <Filter
          id="repository"
          label={t('run.repository')}
          value={repository}
          onChange={(value) => change({ repository: value, cursor: null })}
          options={[['', t('common.all')], ...(settings.data?.repositories ?? []).map((item) => [item.id, item.id] as const)]}
        />
        <SavedFilters workspace={workspace} screen="runs" />
        <Since name="since" />
      </Stack>
      <QueryState query={runs}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{status || repository || since ? t('runs.emptyFilter') : t('runs.empty')}</Typography>
            ) : (
              <DataTable
                label={t('runs.title')}
                rows={page.items}
                rowKey={(run) => run.id}
                columns={[
                  {
                    title: t('runs.created'),
                    cell: (run) => (
                      <Link component={NextLink} href={`/w/${workspace}/runs/${run.id}`} aria-label={t('runs.open', { time: formatTime(run.createdAt, i18n.language) })}>
                        <Time value={run.createdAt} />
                      </Link>
                    ),
                  },
                  { title: t('runs.status'), cell: (run) => <StatusChip kind="run" value={run.status} /> },
                  { title: t('runs.checked'), numeric: true, cell: (run) => (run.results && run.repair === null ? t('run.stageCount', { done: run.results.checked, total: run.results.units }) : null) },
                  { title: t('runs.findings'), numeric: true, cell: (run) => (run.results?.findings ?? (run.proposal === null ? null : t('runs.inReport'))) },
                  { title: t('runs.mode'), cell: (run) => (run.repair === null ? t(`mode.${run.mode}`) : t('runs.repair')) },
                  { title: t('runs.repositories'), cell: (run) => run.repositories.join(', ') },
                  { title: t('runs.by'), cell: (run) => startedBy(run, t) },
                ]}
              />
            )}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
      {starting ? <StartRunDialog workspace={workspace} onClose={() => setStarting(false)} /> : null}
    </Stack>
  );
}
