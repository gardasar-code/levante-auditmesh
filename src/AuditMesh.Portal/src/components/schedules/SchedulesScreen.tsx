'use client';

import { useState } from 'react';
import NextLink from 'next/link';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { NeedsRole } from '@/components/design/NeedsRole';
import { QueryState } from '@/components/design/QueryState';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime } from '@/components/design/Time';
import { useCaller } from '@/components/shell/CallerContext';
import { dayName, formatIn, ownTimeZone, readCron } from '@/lib/cron';
import { deleteSchedule, pauseSchedule, useListSchedules } from '@/lib/generated/api';
import type { ScheduleView } from '@/lib/generated/model';
import { canManageRuns } from '@/lib/rights';

import { ScheduleDialog } from './ScheduleDialog';

export function SchedulesScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const manages = canManageRuns(useCaller().role);
  const client = useQueryClient();
  const schedules = useListSchedules(workspace, { query: { refetchInterval: 30_000 } });
  // Undefined: closed. Null: a new schedule.
  const [edited, setEdited] = useState<ScheduleView | null>();
  const [removed, setRemoved] = useState<ScheduleView | null>(null);
  const act = useMutation({
    mutationFn: ({ schedule, remove }: { schedule: ScheduleView; remove?: boolean }) => {
      const options = { headers: { 'Idempotency-Key': crypto.randomUUID() } };
      return remove
        ? deleteSchedule(workspace, schedule.id, { expectedVersion: schedule.version }, options)
        : pauseSchedule(workspace, schedule.id, { paused: !schedule.paused, expectedVersion: schedule.version }, options);
    },
    onSettled: async () => {
      setRemoved(null);
      await client.invalidateQueries();
    },
  });

  return (
    <Stack spacing={4}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', gap: 4, flexWrap: 'wrap' }}>
        <Typography variant="h1">{t('schedules.title')}</Typography>
        {manages ? (
          <Button variant="contained" onClick={() => setEdited(null)}>
            {t('schedules.create')}
          </Button>
        ) : null}
      </Stack>
      {manages ? null : <NeedsRole role="operator">{t('schedules.needs')}</NeedsRole>}
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('schedules.help')}
      </Typography>
      {act.error ? <ErrorMessage error={act.error} /> : null}
      <QueryState query={schedules}>
        {(items) =>
          items.length === 0 ? (
            <Typography>{t('schedules.empty')}</Typography>
          ) : (
            <DataTable
              label={t('schedules.title')}
              rows={items}
              rowKey={(item) => item.schedule.id}
              columns={[
                {
                  title: t('schedules.name'),
                  cell: ({ schedule }) => (
                    <>
                      {schedule.id}
                      <Typography color="textSecondary">{t(`schedules.origins.${schedule.origin}`)}</Typography>
                    </>
                  ),
                },
                { title: t('schedules.state'), cell: ({ schedule }) => <StatusChip kind="schedule" value={schedule.active ? (schedule.paused ? 'paused' : 'active') : 'off'} /> },
                {
                  title: t('schedules.when'),
                  cell: ({ schedule }) => (
                    <>
                      <When cron={schedule.cron} />
                      <Typography color="textSecondary">{schedule.timeZone}</Typography>
                    </>
                  ),
                },
                {
                  title: t('schedules.next'),
                  cell: ({ schedule, next: [moment] }) => {
                    if (!moment) {
                      return t('common.none');
                    }

                    const there = formatIn(moment, i18n.language, schedule.timeZone);
                    const here = formatIn(moment, i18n.language, ownTimeZone());
                    return (
                      <>
                        <time dateTime={moment}>{there}</time>
                        {here === there ? null : <Typography color="textSecondary">{t('schedules.yourTime', { time: here })}</Typography>}
                      </>
                    );
                  },
                },
                { title: t('schedules.what'), cell: ({ schedule }) => `${t(`mode.${schedule.mode}`)}: ${describeTarget(schedule) ?? t('schedules.everything')}` },
                {
                  title: t('schedules.last'),
                  cell: ({ last, missed }) => (
                    <Stack spacing={1} sx={{ alignItems: 'start' }}>
                      {last ? (
                        <>
                          <Link component={NextLink} href={`/w/${workspace}/runs/${last.id}`} aria-label={t('runs.open', { time: formatTime(last.createdAt, i18n.language) })}>
                            {formatTime(last.createdAt, i18n.language)}
                          </Link>
                          <StatusChip kind="run" value={last.status} />
                        </>
                      ) : (
                        <span>{t('schedules.never')}</span>
                      )}
                      {missed ? (
                        <Typography sx={{ maxWidth: '40ch' }}>
                          {t('schedules.missed', { count: missed.count, time: formatTime(missed.last, i18n.language) })} {t(`schedules.missedReasons.${missed.reason}`)}
                        </Typography>
                      ) : null}
                    </Stack>
                  ),
                },
                ...(manages
                  ? [
                      {
                        title: t('schedules.actions'),
                        cell: ({ schedule }: { schedule: ScheduleView }) => (
                          <Stack direction="row" sx={{ flexWrap: 'wrap' }}>
                            {schedule.active ? (
                              <Button size="small" disabled={act.isPending} onClick={() => act.mutate({ schedule })} aria-label={t(schedule.paused ? 'schedules.resumeOf' : 'schedules.pauseOf', { id: schedule.id })}>
                                {t(schedule.paused ? 'schedules.resume' : 'schedules.pause')}
                              </Button>
                            ) : null}
                            {schedule.origin === 'operator' ? (
                              <>
                                <Button size="small" onClick={() => setEdited(schedule)} aria-label={t('schedules.editOf', { id: schedule.id })}>
                                  {t('schedules.edit')}
                                </Button>
                                <Button size="small" color="error" onClick={() => setRemoved(schedule)} aria-label={t('schedules.deleteOf', { id: schedule.id })}>
                                  {t('schedules.delete')}
                                </Button>
                              </>
                            ) : null}
                          </Stack>
                        ),
                      },
                    ]
                  : []),
              ]}
            />
          )
        }
      </QueryState>
      {edited !== undefined ? <ScheduleDialog workspace={workspace} schedule={edited} onClose={() => setEdited(undefined)} /> : null}
      <Dialog open={removed !== null} onClose={() => setRemoved(null)} aria-labelledby="delete-title">
        <DialogTitle id="delete-title">{t('schedules.deleteTitle', { id: removed?.id })}</DialogTitle>
        <DialogContent>{t('schedules.deleteText')}</DialogContent>
        <DialogActions>
          <Button onClick={() => setRemoved(null)}>{t('common.cancel')}</Button>
          <Button color="error" loading={act.isPending} onClick={() => act.mutate({ schedule: removed!, remove: true })}>
            {t('schedules.delete')}
          </Button>
        </DialogActions>
      </Dialog>
    </Stack>
  );
}

const describeTarget = ({ group, repositories }: ScheduleView) => group ?? (repositories.length > 0 ? repositories.join(', ') : null);

function When({ cron }: Readonly<{ cron: string }>) {
  const { t, i18n } = useTranslation();
  const plan = readCron(cron);
  return plan ? t(`schedules.plans.${plan.frequency}`, { time: plan.time, day: dayName(plan.day, i18n.language) }) : <Box component="code" sx={{ whiteSpace: 'nowrap' }}>{cron}</Box>;
}
