'use client';

import Alert from '@mui/material/Alert';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { formatTime, Time } from '@/components/design/Time';
import { useGetSystemState } from '@/lib/generated/api';

export function formatBytes(value: number, locale: string): string {
  const units = ['byte', 'kilobyte', 'megabyte', 'gigabyte', 'terabyte'];
  const step = Math.min(units.length - 1, value < 1 ? 0 : Math.floor(Math.log10(value) / 3));
  return new Intl.NumberFormat(locale, { style: 'unit', unit: units[step], maximumFractionDigits: step === 0 ? 0 : 1 }).format(value / 1000 ** step);
}

export function StateTab() {
  const { t, i18n } = useTranslation();
  const state = useGetSystemState({ query: { refetchInterval: 10_000 } });
  const number = new Intl.NumberFormat(i18n.language);
  const size = (value: number | null) => (value === null ? t('common.unknown') : formatBytes(value, i18n.language));

  return (
    <QueryState query={state}>
      {({ at, schema, queue, workers, scheduler, storage, alerts }) => (
        <Stack spacing={6}>
          <Typography color="textSecondary">{t('state.at', { time: formatTime(at, i18n.language) })}</Typography>
          {alerts.length > 0 ? (
            <Section title={t('state.alerts')}>
              {alerts.map((alert) => <Alert key={alert} severity="warning">{t(`state.alert.${alert}`)}</Alert>)}
            </Section>
          ) : null}
          <Section title={t('state.queue')}>
            {queue.lost > 0 ? <Alert severity="warning">{t('state.lostHelp')}</Alert> : null}
            <Facts
              items={[
                [t('state.waiting'), number.format(queue.waiting)],
                ...(queue.oldestWaitingAt ? [[t('state.oldest'), <Time key="oldest" value={queue.oldestWaitingAt} />] as const] : []),
                [t('state.later'), number.format(queue.later)],
                [t('state.running'), number.format(queue.running)],
                [t('state.lost'), number.format(queue.lost)],
                [t('state.blocked'), number.format(queue.blockedRuns)],
                [t('state.deferred'), number.format(queue.deferredRuns)],
              ]}
            />
          </Section>
          <Section title={t('state.workers')}>
            {workers.length > 0 ? (
              <DataTable
                label={t('state.workers')}
                rows={workers}
                rowKey={(item) => item.name}
                columns={[
                  { title: t('state.process'), cell: (item) => <code>{item.name}</code> },
                  { title: t('state.version'), cell: (item) => item.version },
                  { title: t('state.slots'), cell: (item) => number.format(item.slots) },
                  { title: t('state.seen'), cell: (item) => <Time value={item.seenAt} /> },
                  { title: t('state.cache'), cell: (item) => (item.cache ? t('state.cacheSize', { size: size(item.cache.bytes), free: size(item.cache.freeBytes) }) : t('common.unknown')) },
                  { title: t('state.takes'), cell: (item) => (item.problem ? t(`state.problem.${item.problem}`) : t(item.agrees ? 'state.takesWork' : 'state.differs')) },
                ]}
              />
            ) : (
              <Typography color="textSecondary">{t('state.noWorkers')}</Typography>
            )}
          </Section>
          <Section title={t('state.scheduler')}>
            <Facts
              items={[
                [t('state.triggers'), number.format(scheduler.triggers)],
                [t('state.next'), scheduler.nextAt ? <Time key="next" value={scheduler.nextAt} /> : t('common.none')],
              ]}
            />
          </Section>
          <Section title={t('state.storage')}>
            <Facts
              items={[
                [t('state.artifacts'), number.format(storage.artifacts)],
                [t('state.size'), formatBytes(storage.bytes, i18n.language)],
                [t('state.free'), size(storage.freeBytes)],
              ]}
            />
          </Section>
          <Section title={t('state.database')}>
            <Facts items={[[t('state.migration'), schema.last ?? t('common.unknown')], [t('state.migrations'), number.format(schema.applied)]]} />
          </Section>
          <Alert severity="info">{t('state.backup')}</Alert>
        </Stack>
      )}
    </QueryState>
  );
}
