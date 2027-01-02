'use client';

import { useState } from 'react';
import NextLink from 'next/link';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { ReasonDialog } from '@/components/design/ReasonDialog';
import { StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useResult } from '@/components/design/useResult';
import { useQueryParams } from '@/components/design/useQueryParams';
import { decideApproval, useListApprovals } from '@/lib/generated/api';
import type { ApprovalView } from '@/lib/generated/model';
import { trailLink } from '@/lib/trail';

const commands = { 'run.start': 'start', 'run.cancel': 'cancel', 'finding.recheck': 'recheck', 'finding.triage': 'triage' } as const;

/** A client waits on the other side, so the list looks for new requests by itself. */
const interval = 15_000;

export function ApprovalsScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const { params, change } = useQueryParams();
  const all = params.get('show') === 'all';
  const requests = useListApprovals(workspace, { waiting: !all, cursor: params.get('cursor') ?? undefined, limit: 50 }, { query: { refetchInterval: interval } });
  const { result: outcome, tell } = useResult();
  const [refusing, setRefusing] = useState<ApprovalView | null>(null);
  const decide = useMutation({
    mutationFn: (id: string) => decideApproval(workspace, id, { approved: true }, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSuccess: () => tell(t('approvals.approvedNow')),
    onError: () => tell(null),
    onSettled: () => client.invalidateQueries(),
  });

  const what = (item: ApprovalView) => {
    const known = commands[item.command as keyof typeof commands];
    return known ? t(`approvals.commands.${known}`) : item.command;
  };
  // The requests of one client can have the same content. The end of the number tells them apart, here and for the client.
  const numberOf = (item: ApprovalView) => item.id.slice(-8);
  const result = (item: ApprovalView) => {
    const href = item.status === 'used' ? trailLink({ command: item.command, subject: item.subject, reference: item.reference ?? null }) : null;
    return href ? (
      <Link component={NextLink} href={href} aria-label={t('approvals.resultOf', { number: numberOf(item) })}>
        {t('approvals.result')}
      </Link>
    ) : null;
  };
  const actions = (item: ApprovalView) => (
    <Stack direction="row" sx={{ gap: 2, flexWrap: 'wrap', '& button': { whiteSpace: 'nowrap', overflowWrap: 'normal' } }}>
      {[true, false].map((approved) => (
        <Button
          key={String(approved)} size="small" variant={approved ? 'outlined' : 'text'} color={approved ? 'primary' : 'inherit'}
          disabled={decide.isPending} loading={approved && decide.isPending && decide.variables === item.id}
          aria-label={t(approved ? 'approvals.approveOf' : 'approvals.refuseOf', { what: what(item), requester: item.requester, number: numberOf(item) })}
          onClick={() => (approved ? decide.mutate(item.id) : setRefusing(item))}
        >
          {t(approved ? 'approvals.approve' : 'approvals.refuse')}
        </Button>
      ))}
    </Stack>
  );

  return (
    <Stack spacing={5}>
      <Typography variant="h1">{t('approvals.title')}</Typography>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('approvals.help')}
      </Typography>
      <Filter
        id="show" label={t('approvals.show')} value={all ? 'all' : ''} onChange={(value) => change({ show: value, cursor: null })}
        options={[['', t('approvals.waiting')], ['all', t('common.all')]]}
      />
      {outcome}
      {decide.error ? <ErrorMessage error={decide.error} /> : null}
      <QueryState query={requests}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{t(all ? 'approvals.none' : 'approvals.empty')}</Typography>
            ) : (
              <DataTable
                // The buttons are in the last column.
                cardsBelow="lg"
                label={t('approvals.title')}
                rows={page.items}
                rowKey={(item) => item.id}
                columns={[
                  { title: t('approvals.requester'), cell: (item) => item.requester },
                  {
                    title: t('approvals.what'),
                    cell: (item) => (
                      <Stack spacing={1} sx={{ minWidth: 240, maxWidth: 480 }}>
                        <span>{what(item)}</span>
                        <Typography color="textSecondary">{t('approvals.number', { number: numberOf(item) })}</Typography>
                        <Typography color="textSecondary">{item.subject}</Typography>
                        <Box component="pre" sx={{ m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', typography: 'body2', fontFamily: 'monospace' }}>
                          {item.content}
                        </Box>
                      </Stack>
                    ),
                  },
                  { title: t('approvals.at'), cell: (item) => <Time value={item.requestedAt} /> },
                  { title: t('approvals.until'), cell: (item) => (item.status === 'waiting' || item.status === 'approved' ? <Time value={item.expiresAt} /> : null) },
                  { title: t('approvals.state'), cell: (item) => <Stack spacing={1} sx={{ alignItems: 'start' }}><StatusChip kind="request" value={item.status} />{result(item)}</Stack> },
                  { title: t('approvals.decision'), cell: (item) => (item.canDecide ? actions(item) : item.decidedBy ? (
                    <Stack spacing={1} sx={{ maxWidth: 320, overflowWrap: 'anywhere' }}>
                      <span>{item.decidedBy}</span>
                      {item.reason ? <span>{t('approvals.because', { reason: item.reason })}</span> : null}
                    </Stack>
                  ) : item.status === 'waiting' ? t('approvals.notYours') : null) },
                ]}
              />
            )}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
      {refusing ? (
        <ReasonDialog
          optional title={t('approvals.refuseTitle')} text={t('approvals.refuseText', { what: what(refusing), requester: refusing.requester, number: numberOf(refusing) })} help={t('approvals.reasonHelp')} confirm={t('approvals.confirmRefuse')}
          act={(reason, key) => decideApproval(workspace, refusing.id, { approved: false, reason: reason || null }, { headers: { 'Idempotency-Key': key } })}
          onDone={() => tell(t('approvals.refusedNow'))} onClose={() => setRefusing(null)}
        />
      ) : null}
    </Stack>
  );
}
