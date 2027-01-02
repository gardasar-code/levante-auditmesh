'use client';

import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { duration, formatTime, Time } from '@/components/design/Time';
import { formatIn, ownTimeZone } from '@/lib/cron';
import { useGetSystemState } from '@/lib/generated/api';
import type { SystemAlert } from '@/lib/generated/model';

export function formatBytes(value: number, locale: string): string {
  const units = ['byte', 'kilobyte', 'megabyte', 'gigabyte', 'terabyte'];
  const step = Math.min(units.length - 1, value < 1 ? 0 : Math.floor(Math.log10(value) / 3));
  return new Intl.NumberFormat(locale, { style: 'unit', unit: units[step], maximumFractionDigits: step === 0 ? 0 : 1 }).format(value / 1000 ** step);
}

/** Where the cause of an alert is seen. The others are seen on this page. */
const causes: Partial<Record<SystemAlert, string>> = { runsBlocked: 'runs?status=blocked', agentPaused: 'system', serverFailing: 'system?tab=connections' };

export function StateTab({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const state = useGetSystemState({ query: { refetchInterval: 10_000 } });
  const number = new Intl.NumberFormat(i18n.language);
  const size = (value: number | null) => (value === null ? t('common.unknown') : formatBytes(value, i18n.language));

  return (
    <QueryState query={state}>
      {({ at, schema, queue, workers, scheduler, storage, alerts, history = [] }) => (
        <Stack spacing={6}>
          <Typography color="textSecondary">{t('state.at', { time: formatTime(at, i18n.language) })}</Typography>
          {alerts.length > 0 ? (
            <Section title={t('state.alerts')}>
              {alerts.map((alert) => (
                <Alert key={alert} severity="warning">
                  {t(`state.alert.${alert}`)}{' '}
                  {causes[alert] ? (
                    <Link component={NextLink} href={`/w/${workspace}/${causes[alert]}`} color="inherit">
                      {t('state.cause')}
                    </Link>
                  ) : null}
                </Alert>
              ))}
            </Section>
          ) : null}
          <Section title={t('state.history')}>
            {history.length === 0 ? (
              <Typography>{t('state.noHistory')}</Typography>
            ) : (
              <DataTable
                label={t('state.history')}
                rows={history}
                rowKey={(item) => `${item.alert} ${item.beganAt}`}
                columns={[
                  { title: t('state.what'), cell: (item) => (causes[item.alert] && !item.endedAt ? <Link component={NextLink} href={`/w/${workspace}/${causes[item.alert]}`}>{t(`state.short.${item.alert}`)}</Link> : t(`state.short.${item.alert}`)) },
                  { title: t('state.began'), cell: (item) => <Time value={item.beganAt} /> },
                  { title: t('state.ended'), cell: (item) => (item.endedAt ? <Time value={item.endedAt} /> : t('state.now')) },
                  { title: t('run.elapsed'), cell: (item) => duration(item.beganAt, item.endedAt ?? null, Date.parse(at)) },
                ]}
              />
            )}
          </Section>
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
                [t('state.next'), scheduler.nextAt ? <time key="next" dateTime={scheduler.nextAt}>{formatIn(scheduler.nextAt, i18n.language, ownTimeZone())}</time> : t('common.none')],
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
