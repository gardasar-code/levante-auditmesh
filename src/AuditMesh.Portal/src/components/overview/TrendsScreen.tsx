'use client';

import Alert from '@mui/material/Alert';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { PagedTable } from '@/components/design/PagedTable';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { formatTime, Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetTrends, useGetWorkspace } from '@/lib/generated/api';

import { isKnown, TrendChart } from './TrendChart';

const periods = ['7', '30', '90', '365'] as const;
const measures = ['open', 'new', 'resolved', 'refuted', 'regressed'] as const;

/** Two equal periods over the same repositories. Nothing here is counted by person. */
export function TrendsScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const settings = useGetWorkspace(workspace);
  const days = periods.find((item) => item === params.get('days')) ?? '30';
  const repository = params.get('repository') ?? '';
  const trends = useGetTrends(workspace, { days: Number(days), repository: repository || undefined }, { query: { refetchInterval: 60_000 } });
  const difference = (value: number) => new Intl.NumberFormat(i18n.language, { signDisplay: 'exceptZero' }).format(value);

  return (
    <Stack spacing={6}>
      <Typography variant="h1">{t('trends.title')}</Typography>
      <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
        <Filter
          id="days"
          label={t('trends.length')}
          value={days}
          onChange={(value) => change({ days: value === '30' ? null : value })}
          options={periods.map((item) => [item, t(`overview.periods.${item}`)] as const)}
        />
        <Filter
          id="repository"
          label={t('run.repository')}
          value={repository}
          onChange={(value) => change({ repository: value, repositories: null })}
          options={[['', t('common.all')], ...(settings.data?.repositories ?? []).map((item) => [item.id, item.id] as const)]}
        />
      </Stack>
      <QueryState query={trends}>
        {({ compared, previous, current, repositories, points }) => (
          <Stack spacing={8}>
            <Section title={t('trends.periods')}>
              <Alert severity={compared.length < repositories.length ? 'warning' : 'info'} role="status">
                <Typography>{t('trends.compared', { count: compared.length, total: repositories.length })}</Typography>
                <Typography>{compared.length === 0 ? t('trends.nothing') : t('trends.basis')}</Typography>
              </Alert>
              {compared.length > 0 ? (
                <DataTable
                  label={t('trends.periods')}
                  rows={measures}
                  rowKey={(item) => item}
                  columns={[
                    { title: t('trends.measure'), cell: (item) => t(`trends.measures.${item}`) },
                    { title: t('trends.before', { from: formatTime(previous.from, i18n.language) }), numeric: true, cell: (item) => previous[item] ?? 0 },
                    { title: t('trends.now', { from: formatTime(current.from, i18n.language) }), numeric: true, cell: (item) => current[item] ?? 0 },
                    { title: t('trends.difference'), numeric: true, cell: (item) => difference((current[item] ?? 0) - (previous[item] ?? 0)) },
                  ]}
                />
              ) : null}
            </Section>
            <Section title={t('trends.course')}>
              <Typography color="textSecondary">{t('trends.courseHelp')}</Typography>
              <TrendChart points={points} />
              <DataTable
                label={t('trends.course')}
                rows={points}
                rowKey={(item) => item.at}
                columns={[
                  { title: t('trends.at'), cell: (item) => <Time value={item.at} /> },
                  { title: t('trends.open'), numeric: true, cell: (item) => (isKnown(item) ? item.open : t('common.unknown')) },
                  { title: t('trends.severe'), numeric: true, cell: (item) => (isKnown(item) ? item.severe : t('common.unknown')) },
                  { title: t('trends.fresh'), numeric: true, cell: (item) => item.fresh },
                  { title: t('trends.stale'), numeric: true, cell: (item) => item.stale },
                  { title: t('trends.unknown'), numeric: true, cell: (item) => item.unknown },
                ]}
              />
            </Section>
            <Section title={t('trends.repositories')}>
              <PagedTable
                name="repositories"
                label={t('trends.repositories')}
                rows={repositories}
                rowKey={(item) => item.repository}
                columns={[
                  { title: t('run.repository'), cell: (item) => item.repository },
                  { title: t('trends.previous'), cell: (item) => t(`trends.states.${item.previous}`) },
                  { title: t('trends.current'), cell: (item) => t(`trends.states.${item.current}`) },
                ]}
              />
            </Section>
          </Stack>
        )}
      </QueryState>
    </Stack>
  );
}
