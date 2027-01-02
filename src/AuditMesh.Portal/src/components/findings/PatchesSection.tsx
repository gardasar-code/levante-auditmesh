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
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Facts } from '@/components/design/Facts';
import { NeedsRole } from '@/components/design/NeedsRole';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useCaller } from '@/components/shell/CallerContext';
import { saveText } from '@/lib/download';
import { approvePatch, requestPatch, retryPatch, useGetPatch, useListPatches, withdrawPatch } from '@/lib/generated/api';
import type { FindingPatches, FindingView, PatchStatus, PatchView } from '@/lib/generated/model';
import { canAdminister, canManageRuns } from '@/lib/rights';

/** The address comes from another server. Anything but a page is only shown as text. */
const isPage = (url: string | null): url is string => url !== null && /^https?:\/\//i.test(url);
const moves = (status: PatchStatus) => status === 'requested' || status === 'approved' || status === 'withdrawing';
const canBeWithdrawn = (status: PatchStatus) => status === 'proposed' || status === 'approved' || status === 'published' || status === 'blocked';

export function PatchesSection({ workspace, finding }: Readonly<{ workspace: string; finding: FindingView }>) {
  const { t } = useTranslation();
  const patches = useListPatches(workspace, finding.id, { query: { refetchInterval: (query) => (query.state.data?.items.some((item) => moves(item.status)) ? 3_000 : false) } });
  if (patches.isSuccess && patches.data.items.length === 0 && finding.status !== 'open' && finding.status !== 'regressed') {
    // There is nothing to repair.
    return null;
  }

  if (patches.isSuccess && patches.data.items.length === 0 && patches.data.problem) {
    return (
      <Section title={t('patches.title')}>
        <Typography>
          {t('patches.impossible')} <Reason text={patches.data.problem} />
        </Typography>
      </Section>
    );
  }

  return (
    <Section title={t('patches.title')}>
      <QueryState query={patches}>{(data) => <Patches workspace={workspace} finding={finding} data={data} />}</QueryState>
    </Section>
  );
}

function Patches({ workspace, finding, data }: Readonly<{ workspace: string; finding: FindingView; data: FindingPatches }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const client = useQueryClient();
  const request = useMutation({
    mutationFn: (commit: string) => requestPatch(workspace, finding.id, { commit }, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSettled: () => client.invalidateQueries(),
  });
  const { commit, problem, destination, items } = data;

  return (
    <Stack spacing={4}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch', overflowWrap: 'anywhere' }}>
        {t('patches.help')} {destination ? t('patches.where', { destination }) : t('patches.nowhere')}
      </Typography>
      {problem ? <Typography><Reason text={problem} /></Typography> : null}
      {request.error ? <ErrorMessage error={request.error} /> : null}
      {canManageRuns(caller.role) || !commit || problem ? null : <NeedsRole role="operator">{t('patches.askNeeds')}</NeedsRole>}
      {canManageRuns(caller.role) && commit && !problem ? (
        <Button variant="outlined" loading={request.isPending} onClick={() => request.mutate(commit)} sx={{ alignSelf: 'start' }}>
          {t('patches.request')}
        </Button>
      ) : null}
      {items.map((patch) => (
        <Patch key={patch.id} workspace={workspace} patch={patch} />
      ))}
    </Stack>
  );
}

function Patch({ workspace, patch }: Readonly<{ workspace: string; patch: PatchView }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const client = useQueryClient();
  const [dialog, setDialog] = useState<'change' | 'withdraw' | null>(null);
  const retry = useMutation({
    mutationFn: () => retryPatch(workspace, patch.id, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSettled: () => client.invalidateQueries(),
  });
  const admin = canAdminister(caller.role);
  const close = () => setDialog(null);
  const short = patch.commit.slice(0, 12);

  return (
    <Paper component="article" variant="outlined" aria-label={t('patches.of', { commit: short })} sx={{ p: 4 }}>
      <Stack spacing={3}>
        <Stack direction="row" sx={{ gap: 3, alignItems: 'center', flexWrap: 'wrap' }}>
          <StatusChip kind="patch" value={patch.status} />
          <Time value={patch.createdAt} />
          <Link component={NextLink} href={`/w/${workspace}/runs/${patch.runId}`}>
            {t('patches.run')}
          </Link>
        </Stack>
        {patch.reason ? <Typography><Reason text={patch.reason} /></Typography> : null}
        <Facts
          items={[
            [t('patches.check'), t(`patches.checks.${patch.check}`)],
            [t('patches.commit'), <code key="commit">{short}</code>],
            [t('patches.by'), patch.requestedBy],
            ...(patch.canBeApproved ? [[t('patches.until'), <Time key="until" value={patch.expiresAt} />] as const] : []),
            ...(patch.approvedBy ? [[t('patches.approvedBy'), patch.approvedBy] as const] : []),
            ...(patch.withdrawnBy ? [[t('patches.withdrawnBy'), patch.withdrawnBy] as const] : []),
            ...(patch.url
              ? [[t('patches.published'), isPage(patch.url) ? <Link key="url" href={patch.url} target="_blank" rel="noreferrer">{patch.branch}</Link> : patch.branch] as const]
              : []),
          ]}
        />
        {patch.canBeApproved && !admin ? <Alert severity="info">{t('patches.needsAdmin')}</Alert> : null}
        {retry.error ? <ErrorMessage error={retry.error} /> : null}
        <Stack direction="row" sx={{ gap: 2, flexWrap: 'wrap' }}>
          {patch.contentHash ? (
            <Button variant="outlined" onClick={() => setDialog('change')}>
              {t(patch.canBeApproved && admin ? 'patches.review' : 'patches.show')}
            </Button>
          ) : null}
          {admin && patch.status === 'blocked' ? (
            <Button variant="outlined" loading={retry.isPending} onClick={() => retry.mutate()}>
              {t('patches.retry')}
            </Button>
          ) : null}
          {admin && canBeWithdrawn(patch.status) ? (
            <Button color="error" variant="outlined" onClick={() => setDialog('withdraw')}>
              {t('patches.withdraw')}
            </Button>
          ) : null}
        </Stack>
      </Stack>
      {dialog === 'change' ? <ChangeDialog workspace={workspace} patch={patch} onClose={close} /> : null}
      {dialog === 'withdraw' ? <WithdrawDialog workspace={workspace} patch={patch} onClose={close} /> : null}
    </Paper>
  );
}

/** Whoever approves has the change in front of them, and the hash of exactly this change is sent. */
function ChangeDialog({ workspace, patch, onClose }: Readonly<{ workspace: string; patch: PatchView; onClose: () => void }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const client = useQueryClient();
  const details = useGetPatch(workspace, patch.id);
  const [key] = useState(() => crypto.randomUUID());
  const approve = useMutation({
    mutationFn: (contentHash: string) => approvePatch(workspace, patch.id, { contentHash }, { headers: { 'Idempotency-Key': key } }),
    onSuccess: async () => {
      await client.invalidateQueries();
      onClose();
    },
  });
  const hash = details.data?.patch.contentHash;
  const canApprove = patch.canBeApproved && canAdminister(caller.role);

  return (
    <Dialog open fullWidth maxWidth="md" onClose={approve.isPending ? undefined : onClose} aria-labelledby="patch-title">
      <DialogTitle id="patch-title">{t('patches.changeTitle')}</DialogTitle>
      <DialogContent tabIndex={0}>
        <Stack spacing={3}>
          <QueryState query={details}>
            {({ summary, diff }) => (
              <Stack spacing={3}>
                <Typography color="textSecondary">{t('patches.agentSays')}</Typography>
                <Typography lang="en" sx={{ overflowWrap: 'anywhere' }}>{summary}</Typography>
                <Box component="pre" role="region" lang="en" aria-label={t('patches.diff')} sx={{ m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', typography: 'body2', fontFamily: 'monospace' }}>
                  {diff}
                </Box>
              </Stack>
            )}
          </QueryState>
          {canApprove ? <Alert severity="warning" sx={{ overflowWrap: 'anywhere' }}>{t('patches.approveText', { destination: patch.destination })}</Alert> : null}
          {approve.error ? <ErrorMessage error={approve.error} /> : null}
        </Stack>
      </DialogContent>
      <DialogActions>
        {details.data?.diff ? (
          <Button onClick={() => saveText(`repair-${patch.id}.patch`, details.data.diff!)} sx={{ marginInlineEnd: 'auto' }}>
            {t('patches.download')}
          </Button>
        ) : null}
        <Button onClick={onClose} disabled={approve.isPending}>
          {t(canApprove ? 'common.cancel' : 'patches.close')}
        </Button>
        {canApprove ? (
          <Button variant="contained" disabled={!hash} loading={approve.isPending} onClick={() => hash && approve.mutate(hash)}>
            {t('patches.approve')}
          </Button>
        ) : null}
      </DialogActions>
    </Dialog>
  );
}

function WithdrawDialog({ workspace, patch, onClose }: Readonly<{ workspace: string; patch: PatchView; onClose: () => void }>) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const [key] = useState(() => crypto.randomUUID());
  const withdraw = useMutation({
    mutationFn: () => withdrawPatch(workspace, patch.id, { headers: { 'Idempotency-Key': key } }),
    onSuccess: async () => {
      await client.invalidateQueries();
      onClose();
    },
  });

  return (
    <Dialog open onClose={withdraw.isPending ? undefined : onClose} aria-labelledby="withdraw-title">
      <DialogTitle id="withdraw-title">{t('patches.withdrawTitle')}</DialogTitle>
      <DialogContent>
        <Stack spacing={3}>
          <Typography>{t(patch.status === 'proposed' ? 'patches.refuseText' : 'patches.withdrawText')}</Typography>
          {withdraw.error ? <ErrorMessage error={withdraw.error} /> : null}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} disabled={withdraw.isPending}>
          {t('common.cancel')}
        </Button>
        <Button color="error" loading={withdraw.isPending} onClick={() => withdraw.mutate()}>
          {t('patches.confirmWithdraw')}
        </Button>
      </DialogActions>
    </Dialog>
  );
}
