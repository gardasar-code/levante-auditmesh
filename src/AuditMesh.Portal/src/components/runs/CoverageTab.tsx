'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { useGetContext, useGetCoverage, useGetRunAlerts, useListUnits } from '@/lib/generated/api';
import type { UnitStatus } from '@/lib/generated/model';

import type { TabProps } from './tab';

const unitLimit = 50;

export function CoverageTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const coverage = useGetCoverage(workspace, run.id, { query: { refetchInterval: live, queryKey: ['coverage', workspace, run.id, run.status] } });
  const context = useGetContext(workspace, run.id, { query: { refetchInterval: live, queryKey: ['context', workspace, run.id, run.status] } });

  const alerts = useGetRunAlerts(workspace, run.id, { query: { refetchInterval: live, queryKey: ['alerts', workspace, run.id, run.status] } });

  return (
    <Stack spacing={8}>
      <Section title={t('coverage.units')}>
        <QueryState query={coverage}>
          {({ units }) => (
            <Facts
              items={[
                [t('coverage.checked'), units.checked],
                [t('coverage.reused'), units.reused],
                [t('coverage.planned'), units.planned],
                [t('coverage.deferred'), units.deferred],
                [t('coverage.failed'), units.failed],
              ]}
            />
          )}
        </QueryState>
      </Section>
      <Section title={t('coverage.open')}>
        {coverage.data?.units.deferred === 0 && coverage.data.units.failed === 0 ? (
          <Typography>{coverage.data.units.planned === 0 ? t('coverage.noOpen') : `${t('coverage.planned')}: ${coverage.data.units.planned}`}</Typography>
        ) : (
          <>
            <OpenUnits workspace={workspace} run={run} live={live} status="deferred" />
            <OpenUnits workspace={workspace} run={run} live={live} status="failed" />
          </>
        )}
      </Section>
      <Section title={t('coverage.gaps')}>
        <QueryState query={coverage}>
          {({ gaps }) =>
            gaps.length === 0 ? (
              <Typography>{t('coverage.noGaps')}</Typography>
            ) : (
              <DataTable
                label={t('coverage.gaps')}
                rows={gaps}
                rowKey={(gap) => `${gap.repository} ${gap.kind} ${gap.reason}`}
                columns={[
                  { title: t('run.repository'), cell: (gap) => gap.repository },
                  { title: t('coverage.kind'), cell: (gap) => t(`status.gap.${gap.kind}`) },
                  { title: t('coverage.reason'), cell: (gap) => <span lang="en">{gap.reason}</span> },
                  { title: t('coverage.files'), numeric: true, cell: (gap) => gap.files },
                  { title: t('coverage.examples'), cell: (gap) => gap.examples.slice(0, 3).join(', ') },
                ]}
              />
            )
          }
        </QueryState>
      </Section>
      {context.data?.length === 0 ? null : (
        <Section title={t('coverage.context')}>
          <QueryState query={context}>
            {(calls) => (
              <DataTable
                label={t('coverage.context')}
                rows={calls}
                rowKey={(call) => `${call.server} ${call.capability} ${JSON.stringify(call.arguments)}`}
                columns={[
                  { title: t('coverage.source'), cell: (call) => `${call.server}, ${call.capability}` },
                  { title: t('coverage.question'), cell: (call) => Object.values(call.arguments).join(', ') },
                  { title: t('coverage.result'), cell: (call) => <StatusChip kind="context" value={call.status} /> },
                  { title: t('coverage.reason'), cell: (call) => <span lang="en">{call.reason}</span> },
                ]}
              />
            )}
          </QueryState>
        </Section>
      )}
      {alerts.data?.length === 0 ? null : (
        <Section title={t('coverage.alerts')}>
          <Typography color="textSecondary">{t('coverage.alertsHelp')}</Typography>
          <QueryState query={alerts}>
            {(uses) => (
              <DataTable
                label={t('coverage.alerts')}
                rows={uses}
                rowKey={(use) => `${use.repository} ${use.source} ${use.tool}`}
                columns={[
                  { title: t('run.repository'), cell: (use) => use.repository },
                  { title: t('coverage.tool'), cell: (use) => `${use.tool} ${use.toolVersion ?? ''}`.trim() },
                  { title: t('coverage.source'), cell: (use) => use.source },
                  { title: t('coverage.alertCommit'), cell: (use) => (use.commit ? <code>{use.commit.slice(0, 12)}</code> : null) },
                  { title: t('coverage.alertsUsed'), numeric: true, cell: (use) => use.current },
                  { title: t('coverage.alertsMatched'), numeric: true, cell: (use) => use.matched },
                  { title: t('coverage.alertsStale'), numeric: true, cell: (use) => use.stale },
                  { title: t('coverage.alertsOutside'), numeric: true, cell: (use) => use.outside },
                  { title: t('coverage.reason'), cell: (use) => <span lang="en">{use.reason}</span> },
                ]}
              />
            )}
          </QueryState>
        </Section>
      )}
    </Stack>
  );
}

function OpenUnits({ workspace, run, live, status }: Readonly<TabProps & { status: UnitStatus }>) {
  const { t } = useTranslation();
  const units = useListUnits(workspace, run.id, { status, limit: unitLimit }, { query: { refetchInterval: live, queryKey: ['units', workspace, run.id, run.status, status] } });
  return (
    <QueryState query={units}>
      {(page) =>
        page.items.length === 0 ? null : (
          <>
            <DataTable
              label={t(`coverage.${status as 'deferred'}`)}
              rows={page.items}
              rowKey={(unit) => unit.key}
              columns={[
                { title: t('coverage.unit'), cell: (unit) => unit.key },
                { title: t('runs.status'), cell: (unit) => <StatusChip kind="unit" value={unit.status} /> },
                { title: t('coverage.reason'), cell: (unit) => <span lang="en">{unit.reason}</span> },
              ]}
            />
            {page.nextCursor ? <Typography color="textSecondary">{t('coverage.more', { count: unitLimit })}</Typography> : null}
          </>
        )
      }
    </QueryState>
  );
}
