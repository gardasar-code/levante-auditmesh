'use client';

import { useState } from 'react';
import NextLink from 'next/link';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable, type Column } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { QueryState } from '@/components/design/QueryState';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { StartRunDialog } from '@/components/runs/StartRunDialog';
import { useCaller } from '@/components/shell/CallerContext';
import { useListRepositories } from '@/lib/generated/api';
import { RepositoryCoverage, type RepositoryState } from '@/lib/generated/model';
import { canManageRuns } from '@/lib/rights';

const shortCommit = 12;

/** What is known about every repository. The list itself belongs to the settings and is not changed here. */
export function RepositoriesScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const caller = useCaller();
  const { params, change } = useQueryParams();
  const [starting, setStarting] = useState<string | null>(null);
  const repositories = useListRepositories(workspace, { query: { refetchInterval: 30_000 } });
  const coverage = Object.values(RepositoryCoverage).find((item) => item === params.get('coverage'));
  const home = `/w/${workspace}`;
  const columns: Column<RepositoryState>[] = [
    { title: t('run.repository'), cell: (item) => item.id },
    { title: t('run.branch'), cell: (item) => item.branch },
    { title: t('repositories.coverage'), cell: (item) => <StatusChip kind="coverage" value={item.coverage} /> },
    {
      title: t('repositories.last'),
      cell: ({ id, last, later }) =>
        last ? (
          <Stack>
            <Link component={NextLink} href={`${home}/runs/${last.runId}`} aria-label={t('repositories.lastOf', { repository: id, time: last.finishedAt ? formatTime(last.finishedAt, i18n.language) : '' })}>
              {last.finishedAt ? formatTime(last.finishedAt, i18n.language) : t('common.unknown')}
            </Link>
            <Typography component="span" color="textSecondary">
              {t(`status.run.${last.status}`)}, {t(`mode.${last.mode}`)}
            </Typography>
            {last.commit ? <code>{last.commit.slice(0, shortCommit)}</code> : null}
            {later ? (
              <Link component={NextLink} href={`${home}/runs/${later.runId}`}>
                {t(`repositories.later.${later.status === 'cancelled' ? 'cancelled' : 'failed'}`, { time: later.finishedAt ? formatTime(later.finishedAt, i18n.language) : '' })}
              </Link>
            ) : null}
          </Stack>
        ) : (
          t('common.none')
        ),
    },
    {
      title: t('overview.withResult'),
      cell: ({ last }) => {
        if (!last) {
          return null;
        }

        const { planned, checked, reused, deferred, failed } = last.units;
        const [done, total] = [checked + reused, planned + checked + reused + deferred + failed];
        return (
          <Stack>
            <span>{t('run.stageCount', { done, total })}</span>
            {last.elsewhere ? (
              <Typography component="span" color="textSecondary">
                {t('repositories.together', { done: done + last.elsewhere, total })}
              </Typography>
            ) : null}
          </Stack>
        );
      },
    },
    { title: t('repositories.files'), numeric: true, cell: ({ last }) => last?.filesNotAnalyzed },
    {
      title: t('repositories.findings'),
      numeric: true,
      cell: (item) => (
        <Link component={NextLink} href={`${home}/findings?repository=${item.id}`} aria-label={t('repositories.findingsOf', { repository: item.id, count: item.openFindings })}>
          {item.openFindings}
        </Link>
      ),
    },
    {
      title: t('repositories.links'),
      cell: ({ id, linksRunId }) =>
        linksRunId ? (
          <Link component={NextLink} href={`${home}/runs/${linksRunId}?tab=graph&repository=${id}`} aria-label={t('repositories.linksOf', { repository: id })}>
            {t('repositories.show')}
          </Link>
        ) : (
          t('repositories.noLinks')
        ),
    },
  ];
  if (canManageRuns(caller.role)) {
    columns.push({
      title: t('repositories.audit'),
      cell: (item) => (
        <Button size="small" onClick={() => setStarting(item.id)} aria-label={t('repositories.startOf', { repository: item.id })}>
          {t('repositories.start')}
        </Button>
      ),
    });
  }

  return (
    <Stack spacing={4}>
      <Typography variant="h1">{t('repositories.title')}</Typography>
      <Typography color="textSecondary">{t('repositories.help')}</Typography>
      <Stack direction="row">
        <Filter
          id="coverage"
          label={t('repositories.coverage')}
          value={coverage ?? ''}
          onChange={(value) => change({ coverage: value })}
          options={[['', t('common.all')], ...Object.values(RepositoryCoverage).map((item) => [item, t(`status.coverage.${item}`)] as const)]}
        />
      </Stack>
      <QueryState query={repositories}>
        {(items) => {
          const shown = items.filter((item) => !coverage || item.coverage === coverage);
          return shown.length === 0 ? <Typography>{t('repositories.empty')}</Typography> : <DataTable label={t('repositories.title')} rows={shown} rowKey={(item) => item.id} columns={columns} />;
        }}
      </QueryState>
      {starting ? <StartRunDialog workspace={workspace} only={[starting]} onClose={() => setStarting(null)} /> : null}
    </Stack>
  );
}
