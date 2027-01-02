'use client';

import { useState } from 'react';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { duration, Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useListAttempts, useListTasks } from '@/lib/generated/api';
import { AuditTaskStatus, type TaskView } from '@/lib/generated/model';
import { partName } from '@/lib/parts';

import { PartName } from './PartName';
import type { TabProps } from './tab';

const attemptLimit = 20;

/** Every step of the run: what waits, for what, and how often it was tried. */
export function WorkTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const [open, setOpen] = useState<TaskView | null>(null);
  const status = Object.values(AuditTaskStatus).find((item) => item === params.get('task'));
  const cursor = params.get('cursor') ?? undefined;
  const tasks = useListTasks(workspace, run.id, { status, cursor, limit: 50 }, { query: { refetchInterval: live, queryKey: ['task-list', workspace, run.id, run.status, status, cursor] } });

  return (
    <Section title={t('work.title')}>
      <Stack direction="row">
        <Filter
          id="task"
          label={t('runs.status')}
          value={status ?? ''}
          onChange={(value) => change({ task: value, cursor: null })}
          options={[['', t('common.all')], ...Object.values(AuditTaskStatus).map((item) => [item, t(`status.task.${item}`)] as const)]}
        />
      </Stack>
      <QueryState query={tasks}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{t('work.empty')}</Typography>
            ) : (
              <DataTable
                label={t('work.title')}
                rows={page.items}
                rowKey={(task) => task.id}
                columns={[
                  { title: t('work.stage'), cell: (task) => t(`stage.${task.stage}`) },
                  { title: t('work.task'), cell: (task) => <PartName workspace={workspace} part={task.key} /> },
                  { title: t('runs.status'), cell: (task) => <StatusChip kind="task" value={task.status} /> },
                  { title: t('coverage.reason'), cell: (task) => <Reason text={task.error ?? task.deferReason} /> },
                  { title: t('work.next'), cell: (task) => (task.status === 'pending' && (task.attempts > 0 || task.deferReason) ? <Time value={task.availableAt} /> : null) },
                  {
                    title: t('work.attempts'),
                    cell: (task) => (
                      <Button size="small" onClick={() => setOpen(task)} aria-label={t('work.show', { task: `${t(`stage.${task.stage}`)}, ${partName(task.key, t)}` })}>
                        {t('work.open')}
                      </Button>
                    ),
                  },
                ]}
              />
            )}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
      {open ? <Attempts workspace={workspace} run={run} live={live} task={open} onClose={() => setOpen(null)} /> : null}
    </Section>
  );
}

function Attempts({ workspace, run, live, task, onClose }: Readonly<TabProps & { task: TaskView; onClose: () => void }>) {
  const { t } = useTranslation();
  const attempts = useListAttempts(workspace, run.id, task.id, { limit: attemptLimit }, { query: { refetchInterval: live, queryKey: ['attempts', workspace, run.id, run.status, task.id] } });
  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="md" aria-labelledby="attempts-title">
      <DialogTitle id="attempts-title" sx={{ overflowWrap: 'anywhere' }}>
        {t('work.attempts')}: {t(`stage.${task.stage}`)}, {partName(task.key, t)}
      </DialogTitle>
      {/* The text can be longer than the screen: the keyboard has to reach it to scroll. */}
      <DialogContent tabIndex={0}>
        <QueryState query={attempts}>
          {(page) =>
            page.items.length === 0 ? (
              <Typography>{t('work.notStarted')}</Typography>
            ) : (
              <>
                <DataTable
                  label={t('work.attempts')}
                  rows={page.items}
                  rowKey={(item) => String(item.number)}
                  columns={[
                    { title: t('work.started'), cell: (item) => <Time value={item.startedAt} /> },
                    { title: t('work.duration'), numeric: true, cell: (item) => (item.finishedAt ? duration(item.startedAt, item.finishedAt, 0) : t('common.unknown')) },
                    // Without an end the worker is still busy or has disappeared. The list cannot tell which.
                    { title: t('coverage.result'), cell: (item) => (item.outcome ? <StatusChip kind="task" value={item.outcome} /> : t('work.noEnd')) },
                    { title: t('coverage.reason'), cell: (item) => <Reason text={item.error} /> },
                  ]}
                />
                {page.nextCursor ? <Typography color="textSecondary">{t('work.newest', { count: attemptLimit })}</Typography> : null}
              </>
            )
          }
        </QueryState>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{t('common.close')}</Button>
      </DialogActions>
    </Dialog>
  );
}
