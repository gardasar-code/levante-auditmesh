'use client';

import NextLink from 'next/link';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { CopyButton } from '@/components/design/CopyButton';
import { Disclosure } from '@/components/design/Disclosure';
import { Facts } from '@/components/design/Facts';
import { Meter } from '@/components/design/Meter';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { Time } from '@/components/design/Time';
import { getGetReportUrl, useGetCoverage } from '@/lib/generated/api';
import type { CandidateStatus, RunDetails } from '@/lib/generated/model';
import { useProfileName } from '@/lib/profiles';
import { isFinal } from '@/lib/runs';

import type { TabProps } from './tab';

export function OverviewTab({ workspace, run, live, details }: Readonly<TabProps & { details: RunDetails }>) {
  const { t } = useTranslation();
  const profileName = useProfileName();
  const coverage = useGetCoverage(workspace, run.id, { query: { refetchInterval: live, queryKey: ['coverage', workspace, run.id, run.status] } });

  const available = details.reports.filter((report) => !report.removed);

  const statements = (verdict: CandidateStatus, count: number) => (count === 0 ? 0 : (
    <Link component={NextLink} href={`/w/${workspace}/runs/${run.id}?tab=statements&verdict=${verdict}`} aria-label={t('run.showStatements', { verdict: t(`status.statement.${verdict}`), count })}>
      {count}
    </Link>
  ));
  // While the audit runs, people look at the progress. Afterwards they look at what came out.
  const final = isFinal(run.status);
  const stages = (
    <Section title={t('run.progress')}>
      <Stack component="ol" spacing={2} sx={{ m: 0, p: 0, listStyle: 'none', maxWidth: 640 }}>
        {details.stages.map((item) => {
          const { stage, completed: done, failed } = item;
          const total = done + failed + item.pending + item.running + item.blocked + item.cancelled;
          return (
            <li key={stage}>
              <Meter
                label={t(`stage.${stage}`)} done={done} total={total} warning={failed > 0}
                value={`${total === 0 ? t('run.stageWaiting') : t('run.stageCount', { done, total })}${failed > 0 ? `, ${t('run.stageFailed', { count: failed })}` : ''}`}
              />
            </li>
          );
        })}
      </Stack>
    </Section>
  );

  return (
    <Stack spacing={8}>
      {final ? null : stages}
      {run.repair !== null ? null : (
        <Section title={t('run.results')}>
          <QueryState query={coverage}>
            {({ candidates, profiles = [] }) => (
              <Facts
                items={[
                  ...(profiles.length > 0 ? [[t('coverage.profile'), profiles.map((item) => profileName(item.profile)).join(', ')] as const] : []),
                  [t('run.confirmed'), statements('confirmed', candidates.confirmed)],
                  [t('run.undecided'), statements('inconclusive', candidates.inconclusive)],
                  ...(candidates.pending > 0 ? [[t('run.waiting'), statements('pending', candidates.pending)] as const] : []),
                  [t('run.refuted'), statements('refuted', candidates.refuted)],
                  [t('run.rejected'), statements('rejected', candidates.rejected)],
                ]}
              />
            )}
          </QueryState>
          {run.results?.findings ? (
            <Link component={NextLink} href={`/w/${workspace}/findings?status=all&run=${run.id}`}>
              {t('run.showFindings', { count: run.results.findings })}
            </Link>
          ) : null}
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
      {final ? stages : null}
      <Disclosure title={t('run.support')}>
        <Facts
          items={[
            [t('run.id'), <span key="id"><code>{run.id}</code> <CopyButton text={run.id} name={t('run.id')} /></span>],
            [t('run.trace'), run.traceId ? <span key="trace"><code>{run.traceId}</code> <CopyButton text={run.traceId} name={t('run.trace')} /></span> : t('run.noTrace')],
          ]}
        />
      </Disclosure>
    </Stack>
  );
}
