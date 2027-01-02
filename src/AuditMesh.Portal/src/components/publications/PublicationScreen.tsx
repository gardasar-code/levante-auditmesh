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

import { BackLink } from '@/components/design/BackLink';
import { DataTable } from '@/components/design/DataTable';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { ReasonDialog } from '@/components/design/ReasonDialog';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useResult } from '@/components/design/useResult';
import { useCaller } from '@/components/shell/CallerContext';
import { isPage } from '@/lib/address';
import { approvePublication, refusePublication, retryDelivery, useGetPublication } from '@/lib/generated/api';
import type { DeliveryView, PublicationDetails, PublicationView } from '@/lib/generated/model';
import { canAdminister, canTriage } from '@/lib/rights';

const waits = (delivery: DeliveryView) => delivery.status === 'pending' || delivery.status === 'sending';

export function PublicationScreen({ workspace, publication: id }: Readonly<{ workspace: string; publication: string }>) {
  const publication = useGetPublication(workspace, id, { query: { refetchInterval: (query) => (query.state.data?.deliveries.some(waits) ? 3_000 : false) } });
  return <QueryState query={publication}>{(details) => <Details workspace={workspace} details={details} />}</QueryState>;
}

function Details({ workspace, details: { publication, deliveries } }: Readonly<{ workspace: string; details: PublicationDetails }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const [asking, setAsking] = useState<'approve' | 'refuse' | null>(null);
  const { result, tell } = useResult();
  const canApprove = publication.state === 'planned' && publication.issues.length > 0 && canAdminister(caller.role);

  return (
    <Stack spacing={8}>
      <Stack spacing={3}>
        <BackLink href={`/w/${workspace}/publications`}>{t('app.publications')}</BackLink>
        <Typography variant="h1">{t('publications.planTitle')}</Typography>
        <Box>
          <StatusChip kind="publication" value={publication.state} />
        </Box>
        <Facts
          items={[
            [t('publications.destination'), publication.destination],
            [t('publications.by'), publication.createdBy],
            [t('publications.created'), <Time key="created" value={publication.createdAt} />],
            ...(publication.state === 'planned' ? [[t('publications.until'), <Time key="until" value={publication.expiresAt} />] as const] : []),
            ...(publication.approvedBy ? [[t('publications.approvedBy'), publication.approvedBy] as const] : []),
            ...(publication.refusedBy ? [[t('publications.refusedBy'), publication.refusedBy] as const, [t('triage.reason'), publication.refusalReason] as const] : []),
          ]}
        />
        {result}
        {publication.state === 'planned' ? <Alert severity="info">{t(canApprove ? 'publications.read' : 'publications.needsAdmin')}</Alert> : null}
        {publication.remaining > 0 ? <Typography>{t('publications.remaining', { count: publication.remaining })}</Typography> : null}
        <Stack direction="row" sx={{ gap: 2, flexWrap: 'wrap' }}>
          {canApprove ? (
            <Button variant="contained" onClick={() => setAsking('approve')}>
              {t('publications.approve')}
            </Button>
          ) : null}
          {publication.state === 'planned' && canTriage(caller.role) ? (
            <Button color="error" variant="outlined" onClick={() => setAsking('refuse')}>
              {t('publications.refuse')}
            </Button>
          ) : null}
        </Stack>
      </Stack>
      {deliveries.length > 0 ? <Deliveries workspace={workspace} publication={publication} deliveries={deliveries} /> : null}
      <Section title={t('publications.texts')}>
        {publication.issues.map(({ findingId, action, issue }) => (
          <Paper key={findingId} component="article" variant="outlined" aria-label={issue.title} sx={{ p: 4 }}>
            <Stack spacing={3}>
              <Typography variant="h4" component="h3" lang="en" sx={{ overflowWrap: 'anywhere' }}>
                {issue.title}
              </Typography>
              <Facts
                items={[
                  [t('publications.action'), t(`publications.actions.${action}`)],
                  [t('publications.labels'), issue.labels.join(', ') || t('common.none')],
                  [
                    t('publications.finding'),
                    <Link key="finding" component={NextLink} href={`/w/${workspace}/findings/${findingId}`} aria-label={t('publications.findingOf', { title: issue.title })}>
                      {t('publications.openFinding')}
                    </Link>,
                  ],
                ]}
              />
              <Box component="pre" lang="en" sx={{ m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', typography: 'body2', fontFamily: 'monospace' }}>
                {issue.body}
              </Box>
            </Stack>
          </Paper>
        ))}
      </Section>
      {asking === 'approve' ? <ApproveDialog workspace={workspace} publication={publication} onDone={() => tell(t('publications.approvedNow'))} onClose={() => setAsking(null)} /> : null}
      {asking === 'refuse' ? (
        <ReasonDialog
          title={t('publications.refuseTitle')} text={t('publications.refuseText')} confirm={t('publications.confirmRefuse')}
          act={(reason, key) => refusePublication(workspace, publication.id, { reason }, { headers: { 'Idempotency-Key': key } })} onDone={() => tell(t('publications.refusedNow'))} onClose={() => setAsking(null)}
        />
      ) : null}
    </Stack>
  );
}

function ApproveDialog({ workspace, publication, onDone, onClose }: Readonly<{ workspace: string; publication: PublicationView; onDone: () => void; onClose: () => void }>) {
  const { t } = useTranslation();
  const client = useQueryClient();
  // The same key for a second click: the approval counts once.
  const [key] = useState(() => crypto.randomUUID());
  const approve = useMutation({
    mutationFn: () => approvePublication(workspace, publication.id, { contentHash: publication.contentHash }, { headers: { 'Idempotency-Key': key } }),
    onSuccess: async () => {
      await client.invalidateQueries();
      onClose();
      onDone();
    },
  });

  return (
    <Dialog open onClose={approve.isPending ? undefined : onClose} aria-labelledby="approve-title">
      <DialogTitle id="approve-title">{t('publications.approveTitle')}</DialogTitle>
      <DialogContent>
        <Stack spacing={3}>
          <Typography sx={{ overflowWrap: 'anywhere' }}>{t('publications.approveText', { count: publication.issues.length, destination: publication.destination })}</Typography>
          {approve.error ? <ErrorMessage error={approve.error} /> : null}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} disabled={approve.isPending}>
          {t('common.cancel')}
        </Button>
        <Button variant="contained" loading={approve.isPending} onClick={() => approve.mutate()}>
          {t('publications.send')}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function Deliveries({ workspace, publication, deliveries }: Readonly<{ workspace: string; publication: PublicationView; deliveries: DeliveryView[] }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const client = useQueryClient();
  const retry = useMutation({
    mutationFn: (delivery: string) => retryDelivery(workspace, publication.id, delivery, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSettled: () => client.invalidateQueries(),
  });
  const titleOf = (delivery: DeliveryView) => publication.issues.find((item) => item.findingId === delivery.findingId)?.issue.title ?? delivery.findingId;
  const stopped = (delivery: DeliveryView) => delivery.status === 'blocked' || delivery.status === 'failed';

  return (
    <Section title={t('publications.deliveries')}>
      {retry.error ? <ErrorMessage error={retry.error} /> : null}
      <DataTable
        label={t('publications.deliveries')}
        rows={deliveries}
        rowKey={(item) => item.id}
        columns={[
          { title: t('publications.issue'), cell: (item) => (isPage(item.url) ? <Link href={item.url} target="_blank" rel="noreferrer" lang="en">{titleOf(item)}</Link> : <span lang="en">{titleOf(item)}</span>) },
          { title: t('publications.state'), cell: (item) => <StatusChip kind="delivery" value={item.status} /> },
          { title: t('publications.reason'), cell: (item) => <Reason text={item.reason} /> },
          { title: t('publications.attempts'), numeric: true, cell: (item) => item.attempts },
          { title: t('publications.ended'), cell: (item) => (item.finishedAt ? <Time value={item.finishedAt} /> : null) },
          ...(canAdminister(caller.role) && deliveries.some(stopped)
            ? [{
                title: t('publications.again'),
                cell: (item: DeliveryView) => stopped(item) ? (
                  <Button size="small" variant="outlined" disabled={retry.isPending} loading={retry.isPending && retry.variables === item.id} aria-label={t('publications.retryOf', { title: titleOf(item) })} onClick={() => retry.mutate(item.id)}>
                    {t('publications.retry')}
                  </Button>
                ) : null,
              }]
            : []),
        ]}
      />
    </Section>
  );
}
