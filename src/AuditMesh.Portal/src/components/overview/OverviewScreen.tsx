'use client';

import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { Facts } from '@/components/design/Facts';
import { Filter } from '@/components/design/Filter';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { formatTime } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetOverview } from '@/lib/generated/api';
import { FindingStatus, RunStatus, Severity } from '@/lib/generated/model';
import { isFinal } from '@/lib/runs';

import { Attention } from './Attention';

const periods = ['7', '30', '90', '365'] as const;

/** Every number is counted by the API and leads to the list with the same filter. */
export function OverviewScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const days = periods.find((item) => item === params.get('days')) ?? '30';
  const overview = useGetOverview(workspace, { days: Number(days) }, { query: { refetchInterval: 30_000 } });
  const home = `/w/${workspace}`;
  const tokens = (value: number | null) => (value === null ? t('common.unknown') : new Intl.NumberFormat(i18n.language).format(value));
  const count = (name: string, value: number, path: string) => [name, (
    <Link key={name} component={NextLink} href={`${home}/${path}`} aria-label={`${name}: ${value}`}>
      {value}
    </Link>
  )] as const;

  return (
    <Stack spacing={6}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', gap: 4, flexWrap: 'wrap' }}>
        <Typography variant="h1">{t('overview.title')}</Typography>
        <Filter
          id="days"
          label={t('overview.period')}
          value={days}
          onChange={(value) => change({ days: value === '30' ? null : value })}
          options={periods.map((item) => [item, t(`overview.periods.${item}`)] as const)}
        />
      </Stack>
      <QueryState query={overview}>
        {({ since, runs, findings, undecided = 0, changes, repositories, units, lastComplete, usage }) => {
          const from = encodeURIComponent(since);
          const inSeverity = (severity: Severity) => findings.filter((item) => item.severity === severity && (item.status === 'open' || item.status === 'regressed')).reduce((sum, item) => sum + item.count, 0);
          const inStatus = (status: FindingStatus) => findings.filter((item) => item.status === status).reduce((sum, item) => sum + item.count, 0);
          const total = units.planned + units.checked + units.reused + units.deferred + units.failed;
          return (
            <Stack spacing={8}>
              <Attention workspace={workspace} blocked={runs.find((item) => item.status === 'blocked')?.count ?? 0} />
              {/* An empty backlog is no good news while something was not checked. */}
              <Alert severity={repositories.complete < repositories.total || repositories.total === 0 ? 'warning' : 'info'} role="status">
                <Typography>{t('overview.complete', { done: repositories.complete, total: repositories.total })}</Typography>
                <Typography>{repositories.complete < repositories.total ? t('overview.gaps') : t('overview.noProof')}</Typography>
                <Link component={NextLink} href={`${home}/repositories`} color="inherit">
                  {t('overview.showRepositories')}
                </Link>
              </Alert>
              <Box sx={{ display: 'grid', gap: 8, gridTemplateColumns: 'repeat(auto-fit, minmax(min(100%, 320px), 1fr))', alignItems: 'start' }}>
                <Section title={t('overview.open')}>
                  <Facts
                    items={[
                      ...Object.values(Severity).reverse().map((item) => count(t(`severity.${item}`), inSeverity(item), `findings?severity=${item}`)),
                      count(t('overview.undecided'), undecided, 'findings?decided=false'),
                    ]}
                  />
                </Section>
                <Section title={t('overview.changes', { time: formatTime(since, i18n.language) })}>
                  <Facts
                    items={[
                      count(t('overview.new'), changes.new, `findings?status=all&newSince=${from}`),
                      count(t('overview.resolved'), changes.resolved, `findings?status=resolved&changedSince=${from}`),
                      count(t('overview.regressed'), changes.regressed, `findings?status=regressed&changedSince=${from}`),
                    ]}
                  />
                </Section>
                <Section title={t('overview.decided')}>
                  <Facts items={([FindingStatus.acceptedRisk, FindingStatus.falsePositive, FindingStatus.suppressed] as const).map((item) => count(t(`status.finding.${item}`), inStatus(item), `findings?status=${item}`))} />
                </Section>
                <Section title={t('overview.runs')}>
                  {runs.length === 0 ? (
                    <Typography>{t('overview.noRuns')}</Typography>
                  ) : (
                    <Facts
                      items={Object.values(RunStatus).flatMap((item) => {
                        const found = runs.find((run) => run.status === item);
                        return found ? [count(t(`status.run.${item}`), found.count, `runs?status=${item}${isFinal(item) ? `&since=${from}` : ''}`)] : [];
                      })}
                    />
                  )}
                  {lastComplete ? (
                    <Link component={NextLink} href={`${home}/runs/${lastComplete.id}`}>
                      {t('overview.lastComplete', { time: formatTime(lastComplete.createdAt, i18n.language) })}
                    </Link>
                  ) : (
                    <Typography>{t('overview.neverComplete')}</Typography>
                  )}
                </Section>
                <Section title={t('overview.units')}>
                  <Typography color="textSecondary">{t('overview.unitsHelp')}</Typography>
                  <Facts
                    items={[
                      [t('overview.withResult'), t('run.stageCount', { done: units.checked + units.reused, total })],
                      [t('coverage.deferred'), units.deferred],
                      [t('coverage.failed'), units.failed],
                      [t('coverage.planned'), units.planned],
                    ]}
                  />
                </Section>
                <Section title={t('overview.usage')}>
                  <Facts
                    items={[
                      [t('usage.calls'), usage.calls],
                      [t('usage.withoutUsage'), usage.callsWithoutUsage],
                      [t('usage.input'), tokens(usage.inputTokens)],
                      [t('usage.output'), tokens(usage.outputTokens)],
                    ]}
                  />
                </Section>
              </Box>
            </Stack>
          );
        }}
      </QueryState>
    </Stack>
  );
}
