'use client';

import { useState } from 'react';
import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { BackLink } from '@/components/design/BackLink';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Facts } from '@/components/design/Facts';
import { Meter } from '@/components/design/Meter';
import { PageHeading } from '@/components/design/PageHeading';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { StatusChip } from '@/components/design/StatusChip';
import { duration, formatTime, Time } from '@/components/design/Time';
import { usePageTitle } from '@/components/design/usePageTitle';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useCaller } from '@/components/shell/CallerContext';
import { cancelRun, finishRun, resumeRun, useGetCoverage, useGetRun } from '@/lib/generated/api';
import type { RunStatus, RunView, WaitView } from '@/lib/generated/model';
import { canManageRuns } from '@/lib/rights';
import { canCancel, canFinish, canResume, isFinal, startedBy } from '@/lib/runs';

import { CompareTab } from './CompareTab';
import { CoverageTab } from './CoverageTab';
import { GraphTab } from './GraphTab';
import { OverviewTab } from './OverviewTab';
import { StartRunDialog } from './StartRunDialog';
import { StatementsTab } from './StatementsTab';
import { UsageTab } from './UsageTab';
import { WorkTab } from './WorkTab';

const tabs = ['overview', 'statements', 'coverage', 'work', 'graph', 'usage', 'compare'] as const;
const pollMs = 2_000;

const messages: Record<RunStatus, 'info' | 'warning' | 'error' | 'success'> = {
  queued: 'info', running: 'info', deferred: 'info', blocked: 'warning', partial: 'warning', succeeded: 'success', failed: 'error', cancelled: 'warning',
};

export function RunScreen({ workspace, run: id }: Readonly<{ workspace: string; run: string }>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const query = useGetRun(workspace, id, { query: { refetchInterval: (state) => (state.state.data && isFinal(state.state.data.run.status) ? false : pollMs) } });
  const tab = tabs.find((item) => item === params.get('tab')) ?? 'overview';
  usePageTitle(query.data ? `${t('run.title')}, ${formatTime(query.data.run.createdAt, i18n.language)}` : t('run.title'));

  return (
    <QueryState query={query} heading={<PageHeading href={`/w/${workspace}/runs`} list={t('app.runs')}>{t('run.title')}</PageHeading>}>
      {(details) => {
        const live: number | false = isFinal(details.run.status) ? false : pollMs;
        const shared = { workspace, run: details.run, live };
        return (
          <Stack spacing={4}>
            <Header workspace={workspace} run={details.run} calls={details.budget.calls} waiting={details.waiting ?? null} seenAt={query.dataUpdatedAt} />
            <Tabs value={tab} onChange={(_, value: string) => change({ tab: value === 'overview' ? null : value, task: null, cursor: null, repository: null, side: null, type: null, link: null, changed: null, cluster: null, page: null, failed: null, base: null, findings: null, links: null, verdict: null, units: null })} variant="scrollable" aria-label={t('run.sections')}>
              {tabs.map((item) => (
                <Tab key={item} value={item} id={`tab-${item}`} aria-controls="run-panel" label={t(`run.tabs.${item}`)} />
              ))}
            </Tabs>
            <div role="tabpanel" id="run-panel" aria-labelledby={`tab-${tab}`}>
              {tab === 'overview' ? <OverviewTab {...shared} details={details} /> : null}
              {tab === 'statements' ? <StatementsTab {...shared} /> : null}
              {tab === 'work' ? <WorkTab {...shared} /> : null}
              {tab === 'coverage' ? <CoverageTab {...shared} /> : null}
              {tab === 'graph' ? <GraphTab {...shared} /> : null}
              {tab === 'usage' ? <UsageTab {...shared} budget={details.budget} /> : null}
              {tab === 'compare' ? <CompareTab {...shared} /> : null}
            </div>
          </Stack>
        );
      }}
    </QueryState>
  );
}

function Header({ workspace, run, calls, waiting, seenAt }: Readonly<{ workspace: string; run: RunView; calls: number; waiting: WaitView | null; seenAt: number }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const client = useQueryClient();
  const [asking, setAsking] = useState(false);
  const [starting, setStarting] = useState(false);
  const act = useMutation({
    mutationFn: (action: typeof cancelRun) => action(workspace, run.id, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSettled: async () => {
      setAsking(false);
      await client.invalidateQueries();
    },
  });

  // A running audit has gaps too, but they are only the work that is left.
  const open = run.results && isFinal(run.status) ? run.results.units - run.results.checked : 0;
  const gaps = run.status === 'partial' || open > 0;
  const coverage = useGetCoverage(workspace, run.id, { query: { enabled: open > 0, queryKey: ['coverage', workspace, run.id, run.status] } });
  const elsewhere = coverage.data?.elsewhere ?? 0;
  // An audit of changes skips what was checked with the same content, so it takes the rest. It cannot take only links or a proposed change.
  const rest = open > elsewhere && coverage.isSuccess && run.proposal === null && run.repair === null && run.mode !== 'crossRepository' && canManageRuns(caller.role);

  return (
    <Stack spacing={3}>
      <BackLink href={`/w/${workspace}/runs`}>{t('app.runs')}</BackLink>
      <Stack direction="row" sx={{ alignItems: 'center', gap: 3, flexWrap: 'wrap' }}>
        <Typography variant="h1">{t('run.title')}</Typography>
        <StatusChip kind="run" value={run.status} />
        <Typography color="textSecondary">
          <Time value={run.createdAt} />, {t(`mode.${run.mode}`)}
        </Typography>
        {canManageRuns(caller.role) && !run.cancelRequested ? (
          <Stack direction="row" spacing={2} sx={{ marginInlineStart: 'auto', flexWrap: 'wrap' }}>
            {canResume(run.status) ? (
              <Button variant="contained" loading={act.isPending} onClick={() => act.mutate(resumeRun)}>
                {t('run.resume')}
              </Button>
            ) : null}
            {canFinish(run) ? (
              <Button variant="outlined" loading={act.isPending} onClick={() => act.mutate(finishRun)}>
                {t('run.finish')}
              </Button>
            ) : null}
            {canCancel(run.status) ? (
              <Button color="error" variant="outlined" onClick={() => setAsking(true)}>
                {t('run.cancel')}
              </Button>
            ) : null}
            {rest ? (
              <Button variant="contained" onClick={() => setStarting(true)}>
                {t('run.rest')}
              </Button>
            ) : null}
          </Stack>
        ) : null}
      </Stack>
      <Alert severity={messages[run.status]} role="status">
        {/* "Everything was checked" would be wrong for a run that checks nothing. */}
        {run.repair !== null && run.status === 'succeeded' ? null : t(`runMessage.${run.status}`)}
        {open > 0 ? <Typography>{t('run.unchecked', { count: open })}</Typography> : null}
        {elsewhere > 0 ? <Typography>{elsewhere >= open ? t('run.elsewhereAll') : t('run.elsewhere', { count: elsewhere })}</Typography> : null}
        {/* Without this it looks as if somebody had read the code again. */}
        {run.status === 'succeeded' && run.repair === null && calls === 0 && run.results ? <Typography>{t(run.results.units > 0 ? 'run.noCalls' : 'run.noUnits')}</Typography> : null}
        {waiting ? (
          <Typography>
            {waiting.until ? <>{t('run.waitTime')} <Time value={waiting.until} /></> : t(waiting.reason === 'anotherRun' ? 'run.waitRun' : 'run.waitWorker')}
            {waiting.run ? <> <Link component={NextLink} href={`/w/${workspace}/runs/${waiting.run}`} color="inherit">{t('run.waitShow')}</Link></> : null}
          </Typography>
        ) : null}
        {/* The reason is a text of the API and is not translated. The plain count is said above already. */}
        {run.statusReason && run.statusReason !== `Not checked: ${open} unit(s) and 0 more file(s).` ? <Typography><Reason text={run.statusReason} /></Typography> : null}
        {run.status === 'blocked' ? (
          <Typography>
            {t(canManageRuns(caller.role) ? 'run.blockedHelp' : 'run.blockedOther')}{' '}
            <Link component={NextLink} href={`/w/${workspace}/system`} color="inherit">
              {t('runs.showAgents')}
            </Link>
          </Typography>
        ) : null}
        {run.proposal === null ? null : <Typography>{t('run.proposal')}</Typography>}
        {run.repair === null ? null : <Typography>{t('run.repair')}</Typography>}
        {run.cancelRequested && !isFinal(run.status) ? <Typography>{t('run.cancelRequested')}</Typography> : null}
        {canFinish(run) ? <Typography>{t('run.finishHelp')}</Typography> : null}
        {canResume(run.status) && !canFinish(run) && run.repair === null && canManageRuns(caller.role) ? <Typography>{t('run.finishNot')}</Typography> : null}
        {gaps ? (
          <Link component={NextLink} href={`/w/${workspace}/runs/${run.id}?tab=coverage`} color="inherit">
            {t('run.showGaps')}
          </Link>
        ) : null}
      </Alert>
      {run.results && run.repair === null ? (
        <Box sx={{ maxWidth: 640 }}>
          <Meter
            label={t('run.coverage')} value={t('run.stageCount', { done: run.results.checked, total: run.results.units })}
            done={run.results.checked} total={run.results.units} warning={gaps}
          />
        </Box>
      ) : null}
      <Facts
        inline
        items={[
          [t('runs.by'), startedBy(run, t)],
          ...(run.cancelledBy ? [[t('runs.stoppedBy'), run.cancelledBy] as const] : []),
          [t('runs.repositories'), run.repositories.join(', ')],
          [t('run.started'), run.startedAt ? <Time key="started" value={run.startedAt} /> : t('run.notStarted')],
          ...(run.finishedAt ? [[t('run.finished'), <Time key="finished" value={run.finishedAt} />] as const] : []),
          // The time of the last answer, so a lost connection does not look like progress.
          ...(run.startedAt ? [[t('run.elapsed'), duration(run.startedAt, run.finishedAt, seenAt)] as const] : []),
        ]}
      />
      {act.error ? <ErrorMessage error={act.error} /> : null}
      {starting ? <StartRunDialog workspace={workspace} only={run.repositories} rest onClose={() => setStarting(false)} /> : null}
      <Dialog open={asking} onClose={() => setAsking(false)} aria-labelledby="cancel-title">
        <DialogTitle id="cancel-title">{t('run.cancelTitle')}</DialogTitle>
        <DialogContent>{t('run.cancelText')}</DialogContent>
        <DialogActions>
          <Button onClick={() => setAsking(false)}>{t('run.keep')}</Button>
          <Button color="error" loading={act.isPending} onClick={() => act.mutate(cancelRun)}>
            {act.isPending ? t('run.cancelling') : t('run.confirmCancel')}
          </Button>
        </DialogActions>
      </Dialog>
    </Stack>
  );
}
