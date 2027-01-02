'use client';

import NextLink from 'next/link';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetContext, useGetCoverage, useGetRunAlerts, useListUnits } from '@/lib/generated/api';
import { useProfileName } from '@/lib/profiles';

import type { TabProps } from './tab';

export function CoverageTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const profileName = useProfileName();
  const coverage = useGetCoverage(workspace, run.id, { query: { refetchInterval: live, queryKey: ['coverage', workspace, run.id, run.status] } });
  const context = useGetContext(workspace, run.id, { query: { refetchInterval: live, queryKey: ['context', workspace, run.id, run.status] } });

  const alerts = useGetRunAlerts(workspace, run.id, { query: { refetchInterval: live, queryKey: ['alerts', workspace, run.id, run.status] } });

  return (
    <Stack spacing={8}>
      <Section title={t('coverage.units')}>
        <QueryState query={coverage}>
          {({ units, elsewhere, profiles = [] }) => (
            <>
              <Facts
                items={[
                  [t('coverage.checked'), units.checked],
                  [t('coverage.reused'), units.reused],
                  [t('coverage.planned'), units.planned],
                  [t('coverage.deferred'), units.deferred],
                  [t('coverage.failed'), units.failed],
                  ...(elsewhere ? [[t('coverage.elsewhere'), elsewhere] as const] : []),
                ]}
              />
              {profiles.length > 0 ? (
                <DataTable
                  label={t('coverage.profiles')}
                  rows={profiles}
                  rowKey={(item) => item.profile}
                  columns={[
                    { title: t('coverage.profile'), cell: (item) => profileName(item.profile) },
                    { title: t('coverage.checked'), numeric: true, cell: (item) => item.units.checked },
                    { title: t('coverage.reused'), numeric: true, cell: (item) => item.units.reused },
                    { title: t('coverage.without'), numeric: true, cell: (item) => item.units.planned + item.units.deferred + item.units.failed },
                  ]}
                />
              ) : null}
            </>
          )}
        </QueryState>
      </Section>
      <Section title={t('coverage.find')}>
        <FindFile workspace={workspace} run={run} live={live} />
      </Section>
      <Section title={t('coverage.open')}>
        <QueryState query={coverage}>
          {({ units, open = [] }) =>
            units.deferred + units.failed === 0 ? (
              <Typography>{units.planned === 0 ? t('coverage.noOpen') : `${t('coverage.planned')}: ${units.planned}`}</Typography>
            ) : (
              <>
                <DataTable
                  label={t('coverage.reasons')}
                  rows={open}
                  rowKey={(item) => `${item.status} ${item.reason}`}
                  columns={[
                    { title: t('coverage.reason'), cell: (item) => <Reason text={item.reason} /> },
                    { title: t('runs.status'), cell: (item) => <StatusChip kind="unit" value={item.status} /> },
                    { title: t('coverage.count'), numeric: true, cell: (item) => item.units },
                    { title: t('coverage.example'), cell: (item) => item.example },
                  ]}
                />
                {open.some((item) => item.status === 'deferred') ? <Typography color="textSecondary" sx={{ maxWidth: '75ch' }}>{t('coverage.openHelp')}</Typography> : null}
                <OpenUnits workspace={workspace} run={run} live={live} />
              </>
            )
          }
        </QueryState>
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
                  { title: t('coverage.reason'), cell: (gap) => <Reason text={gap.reason} /> },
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
                  { title: t('coverage.reason'), cell: (call) => <Reason text={call.reason} /> },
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
                  { title: t('coverage.reason'), cell: (use) => <Reason text={use.reason} /> },
                ]}
              />
            )}
          </QueryState>
        </Section>
      )}
    </Stack>
  );
}

function FindFile({ workspace, run, live }: Readonly<TabProps>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const file = params.get('file') ?? '';
  const units = useListUnits(workspace, run.id, { file, limit: 50 }, { query: { enabled: file !== '', refetchInterval: live, queryKey: ['units', workspace, run.id, run.status, 'file', file] } });
  return (
    <>
      <Stack
        component="form" role="search" direction="row" sx={{ gap: 4, flexWrap: 'wrap', alignItems: 'end' }}
        // The field begins again when the address changes, for example with the button "back".
        key={file}
        onSubmit={(event) => {
          event.preventDefault();
          change({ file: String(new FormData(event.currentTarget).get('file')).trim() });
        }}
      >
        <TextField id="file" name="file" type="search" variant="standard" label={t('coverage.path')} defaultValue={file} sx={{ minWidth: 240 }} slotProps={{ htmlInput: { maxLength: 300 } }} />
        <Button type="submit">{t('findings.search')}</Button>
      </Stack>
      {file ? (
        <QueryState query={units}>
          {(page) =>
            page.items.length === 0 ? (
              <Typography role="status" sx={{ maxWidth: '75ch' }}>{t('coverage.noFile')}</Typography>
            ) : (
              <>
                <DataTable
                  label={t('coverage.find')}
                  rows={page.items}
                  rowKey={(unit) => unit.key}
                  columns={[
                    { title: t('runs.status'), cell: (unit) => <StatusChip kind="unit" value={unit.status} /> },
                    { title: t('coverage.files'), cell: (unit) => unit.matches?.map((path) => <div key={path}><code>{path}</code></div>) },
                    { title: t('run.repository'), cell: (unit) => unit.repository },
                    { title: t('coverage.profile'), cell: (unit) => unit.profile },
                    {
                      title: t('coverage.otherAudit'),
                      cell: (unit) => {
                        if (unit.status === 'checked' || unit.status === 'reused') {
                          return null;
                        }

                        return unit.checkedBy ? (
                          <Link component={NextLink} href={`/w/${workspace}/runs/${unit.checkedBy.runId}`}>
                            {t('coverage.checkedBy', { time: unit.checkedBy.finishedAt ? formatTime(unit.checkedBy.finishedAt, i18n.language) : t('common.unknown') })}
                          </Link>
                        ) : t('coverage.neverChecked');
                      },
                    },
                    { title: t('coverage.reason'), cell: (unit) => <Reason text={unit.reason} /> },
                  ]}
                />
                {page.nextCursor ? <Typography color="textSecondary">{t('coverage.moreFiles')}</Typography> : null}
              </>
            )
          }
        </QueryState>
      ) : null}
    </>
  );
}

function OpenUnits({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const status = (['deferred', 'failed'] as const).find((item) => item === params.get('units'));
  const cursor = params.get('cursor') ?? undefined;
  const units = useListUnits(workspace, run.id, { status, cursor, limit: 50 }, { query: { enabled: status !== undefined, refetchInterval: live, queryKey: ['units', workspace, run.id, run.status, status, cursor] } });
  return (
    <>
      <Stack direction="row">
        <Filter
          id="units"
          label={t('coverage.each')}
          value={status ?? ''}
          onChange={(value) => change({ units: value, cursor: null })}
          options={[['', t('coverage.hidden')], ['deferred', t('coverage.deferred')], ['failed', t('coverage.failed')]]}
        />
      </Stack>
      {status ? (
        <QueryState query={units}>
          {(page) => (
            <>
              {page.items.length === 0 ? <Typography>{t('coverage.noneOfThese')}</Typography> : (
                <DataTable
                  label={t(`coverage.${status}`)}
                  rows={page.items}
                  rowKey={(unit) => unit.key}
                  columns={[
                    { title: t('coverage.unit'), cell: (unit) => unit.key },
                    { title: t('coverage.reason'), cell: (unit) => <Reason text={unit.reason} /> },
                  ]}
                />
              )}
              <Pager next={page.nextCursor} />
            </>
          )}
        </QueryState>
      ) : null}
    </>
  );
}
