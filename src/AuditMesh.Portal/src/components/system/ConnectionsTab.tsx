'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime } from '@/components/design/Time';
import { probeConnection, suspendConnection, useListConnections } from '@/lib/generated/api';
import type { ConnectionProbe, ConnectionView, OfferedCapability } from '@/lib/generated/model';
import { approvalSnippet } from '@/lib/approval';

export function ConnectionsTab({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const connections = useListConnections(workspace);

  return (
    <Stack spacing={6}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('connections.help')}
      </Typography>
      <QueryState query={connections}>
        {(items) =>
          items.length === 0 ? (
            <Typography>{t('connections.empty')}</Typography>
          ) : (
            <Stack spacing={8}>
              {items.map((item) => (
                <Connection key={item.id} workspace={workspace} connection={item} />
              ))}
            </Stack>
          )
        }
      </QueryState>
    </Stack>
  );
}

function Connection({ workspace, connection }: Readonly<{ workspace: string; connection: ConnectionView }>) {
  const { t, i18n } = useTranslation();
  const client = useQueryClient();
  const { id, calls, suspended } = connection;
  const options = () => ({ headers: { 'Idempotency-Key': crypto.randomUUID() } });
  const [asking, setAsking] = useState(false);
  const suspend = useMutation({
    mutationFn: () => suspendConnection(workspace, id, { suspended: !suspended, expectedVersion: connection.version }, options()),
    onSettled: async () => {
      setAsking(false);
      await client.invalidateQueries();
    },
  });
  const probe = useMutation({ mutationFn: () => probeConnection(workspace, id, options()) });
  const error = suspend.error ?? probe.error;

  return (
    <Section title={id}>
      <Facts
        items={[
          [t('connections.state'), <StatusChip key="state" kind="connection" value={suspended ? 'suspended' : !connection.enabled ? 'disabled' : connection.expired ? 'expired' : 'enabled'} />],
          [t('connections.address'), connection.url],
          [t('connections.credential'), t(connection.hasCredential ? 'connections.credentialYes' : 'connections.credentialNo')],
          [t('connections.knows'), t(`connections.kinds.${connection.kind}`)],
          [t('connections.repositories'), connection.repositories.join(', ') || t('connections.allRepositories')],
          [t('connections.sends'), connection.sends.join(', ') || t('common.none')],
          [t('connections.version'), connection.serverVersion ?? t('connections.anyVersion')],
          ...(connection.license ? [[t('connections.license'), connection.license] as const] : []),
          [t('connections.until'), connection.approvedUntil ?? t('connections.noEnd')],
          [t('connections.limit'), connection.maxCallsPerRun],
          [t('connections.calls'), calls ? t('connections.callCounts', { ...calls }) : t('common.none')],
          ...(calls?.lastAt ? [[t('connections.lastCall'), formatTime(calls.lastAt, i18n.language)] as const] : []),
          [t('connections.approved'), connection.approved.map((item) => item.name).join(', ') || t('common.none')],
        ]}
      />
      {error ? <ErrorMessage error={error} /> : null}
      <Stack direction="row" spacing={2}>
        <Button variant="outlined" color={suspended ? 'primary' : 'error'} loading={suspend.isPending} onClick={() => (suspended ? suspend.mutate() : setAsking(true))} aria-label={t(suspended ? 'connections.resumeOf' : 'connections.suspendOf', { id })}>
          {t(suspended ? 'connections.resume' : 'connections.suspend')}
        </Button>
        <Button variant="outlined" loading={probe.isPending} onClick={() => probe.mutate()} aria-label={t('connections.probeOf', { id })}>
          {t('connections.probe')}
        </Button>
      </Stack>
      <Dialog open={asking} onClose={() => setAsking(false)} aria-labelledby={`suspend-${id}`}>
        <DialogTitle id={`suspend-${id}`}>{t('connections.suspendTitle', { id })}</DialogTitle>
        <DialogContent>{t('connections.suspendText')}</DialogContent>
        <DialogActions>
          <Button onClick={() => setAsking(false)}>{t('common.cancel')}</Button>
          <Button color="error" loading={suspend.isPending} onClick={() => suspend.mutate()}>
            {t('connections.suspend')}
          </Button>
        </DialogActions>
      </Dialog>
      {probe.data ? <Offer id={id} probe={probe.data} /> : null}
    </Section>
  );
}

function Offer({ id, probe }: Readonly<{ id: string; probe: ConnectionProbe }>) {
  const { t, i18n } = useTranslation();
  const [copied, setCopied] = useState(false);
  if (probe.problem) {
    return (
      <Alert severity="error">
        {t('connections.noAnswer')} <Reason text={probe.problem} />
      </Alert>
    );
  }

  const snippet = approvalSnippet(probe.offered);
  return (
    <>
      <Typography role="status">{t('connections.answered', { time: formatTime(probe.at, i18n.language) })} {probe.serverVersion ? t('connections.saysVersion', { version: probe.serverVersion }) : null}</Typography>
      <DataTable
        label={t('connections.offered', { id })}
        rows={probe.offered}
        rowKey={(item) => `${item.isTool} ${item.name}`}
        columns={[
          { title: t('connections.capability'), cell: (item: OfferedCapability) => <code>{item.name}</code> },
          { title: t('connections.kind'), cell: (item) => t(item.isTool ? 'connections.tool' : 'connections.resource') },
          { title: t('connections.approval'), cell: (item) => <StatusChip kind="approval" value={item.approval === 'none' && !item.readOnly ? 'writes' : item.approval} /> },
          { title: t('connections.description'), cell: (item) => item.description },
        ]}
      />
      {snippet ? (
        <>
          <Typography sx={{ maxWidth: '65ch' }}>{t('connections.approve')}</Typography>
          <Box component="pre" tabIndex={0} role="region" aria-label={t('connections.snippet')} sx={{ m: 0, p: 3, overflow: 'auto', border: 1, borderColor: 'divider', borderRadius: 1 }}>
            {snippet}
          </Box>
          <Button sx={{ alignSelf: 'start' }} onClick={() => void navigator.clipboard.writeText(snippet).then(() => setCopied(true))}>
            {t(copied ? 'common.copied' : 'common.copy')}
          </Button>
        </>
      ) : null}
    </>
  );
}
