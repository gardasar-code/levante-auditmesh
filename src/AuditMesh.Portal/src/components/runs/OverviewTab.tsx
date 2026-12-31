'use client';

import NextLink from 'next/link';
import Button from '@mui/material/Button';
import LinearProgress from '@mui/material/LinearProgress';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { Time } from '@/components/design/Time';
import { getGetReportUrl, useGetCoverage } from '@/lib/generated/api';
import type { RunDetails } from '@/lib/generated/model';
import { progress } from '@/lib/runs';
import { listAllTasks } from '@/lib/tasks';

import type { TabProps } from './tab';

export function OverviewTab({ workspace, run, live, details }: Readonly<TabProps & { details: RunDetails }>) {
  const { t } = useTranslation();
  const tasks = useQuery({ queryKey: ['tasks', workspace, run.id, run.status], queryFn: ({ signal }) => listAllTasks(workspace, run.id, signal), refetchInterval: live });
  const coverage = useGetCoverage(workspace, run.id, { query: { refetchInterval: live, queryKey: ['coverage', workspace, run.id, run.status] } });

  const available = details.reports.filter((report) => !report.removed);

  return (
    <Stack spacing={8}>
      <Section title={t('run.progress')}>
        <QueryState query={tasks}>
          {(items) => (
            <Stack component="ol" spacing={2} sx={{ m: 0, p: 0, listStyle: 'none', maxWidth: 640 }}>
              {progress(items, run.repair !== null).map(({ stage, done, failed, total }) => (
                <li key={stage}>
                  <Stack direction="row" sx={{ justifyContent: 'space-between', gap: 2 }}>
                    <span>{t(`stage.${stage}`)}</span>
                    <Typography component="span" color="textSecondary">
                      {total === 0 ? t('run.stageWaiting') : t('run.stageCount', { done, total })}
                      {failed > 0 ? `, ${t('run.stageFailed', { count: failed })}` : null}
                    </Typography>
                  </Stack>
                  <LinearProgress variant="determinate" value={total === 0 ? 0 : (100 * done) / total} aria-label={t(`stage.${stage}`)} color={failed > 0 ? 'warning' : 'primary'} />
                </li>
              ))}
            </Stack>
          )}
        </QueryState>
      </Section>
      {run.repair !== null ? null : (
        <Section title={t('run.results')}>
          <QueryState query={coverage}>
            {({ candidates }) => (
              <Facts
                items={[
                  [t('run.confirmed'), candidates.confirmed],
                  [t('run.undecided'), candidates.inconclusive],
                  ...(candidates.pending > 0 ? [[t('run.waiting'), candidates.pending] as const] : []),
                  [t('run.refuted'), candidates.refuted],
                  [t('run.rejected'), candidates.rejected],
                ]}
              />
            )}
          </QueryState>
          <Link component={NextLink} href={`/w/${workspace}/findings`}>
            {t('run.showFindings')}
          </Link>
        </Section>
      )}
      {details.snapshots.length > 0 ? (
        <Section title={t('run.commits')}>
          <DataTable
            label={t('run.commits')}
            rows={details.snapshots}
            rowKey={(item) => item.repository}
            columns={[
              { title: t('run.repository'), cell: (item) => item.repository },
              { title: t('run.branch'), cell: (item) => item.ref },
              { title: t('run.commit'), cell: (item) => <code>{item.commit}</code> },
              { title: t('run.compared'), cell: (item) => (item.baseline ? <code>{item.baseline}</code> : (item.fullReason ?? t('common.none'))) },
            ]}
          />
        </Section>
      ) : null}
      {details.reports.length > 0 ? (
        <Section title={t('run.reports')}>
          {available.length < details.reports.length ? <Typography>{t('run.reportsRemoved')}</Typography> : null}
          {available.length > 0 ? (
            <>
              <Stack direction="row" spacing={2} sx={{ flexWrap: 'wrap' }}>
                {available.map(({ format }) => (
                  <Button key={format} component="a" href={getGetReportUrl(workspace, run.id, { format })} download variant="outlined">
                    {t(`run.reportFiles.${format}`)}
                  </Button>
                ))}
              </Stack>
              <Typography color="textSecondary">
                {t('run.reportsKept')} <Time value={available[0]!.expiresAt} />
              </Typography>
            </>
          ) : null}
        </Section>
      ) : null}
    </Stack>
  );
}
