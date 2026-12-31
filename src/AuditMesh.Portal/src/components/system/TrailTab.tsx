'use client';

import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useListAuditTrail } from '@/lib/generated/api';
import { AccessChannel, AuditOutcome } from '@/lib/generated/model';

export function TrailTab() {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const actor = params.get('actor') ?? '';
  const command = params.get('command') ?? '';
  const channel = Object.values(AccessChannel).find((item) => item === params.get('channel'));
  const outcome = Object.values(AuditOutcome).find((item) => item === params.get('outcome'));
  const trail = useListAuditTrail({ actor: actor || undefined, command: command || undefined, channel, outcome, cursor: params.get('cursor') ?? undefined, limit: 50 });

  return (
    <Stack spacing={4}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('trail.help')}
      </Typography>
      <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
        <Filter
          id="outcome" label={t('trail.outcome')} value={outcome ?? ''} onChange={(value) => change({ outcome: value, cursor: null })}
          options={[['', t('common.all')], ...Object.values(AuditOutcome).map((item) => [item, t(`status.outcome.${item}`)] as const)]}
        />
        <Filter
          id="channel" label={t('trail.channel')} value={channel ?? ''} onChange={(value) => change({ channel: value, cursor: null })}
          options={[['', t('common.all')], ...Object.values(AccessChannel).map((item) => [item, t(`trail.channels.${item}`)] as const)]}
        />
        <Stack
          component="form" role="search" direction="row" sx={{ gap: 4, flexWrap: 'wrap', alignItems: 'end' }}
          // The fields begin again when the address changes, for example with the button "back".
          key={`${actor} ${command}`}
          onSubmit={(event) => {
            event.preventDefault();
            const values = new FormData(event.currentTarget);
            change({ actor: String(values.get('actor')).trim(), command: String(values.get('command')).trim(), cursor: null });
          }}
        >
          <TextField id="actor" name="actor" variant="standard" label={t('trail.actor')} defaultValue={actor} slotProps={{ htmlInput: { maxLength: 100 } }} />
          <TextField id="command" name="command" variant="standard" label={t('trail.command')} placeholder="run.start" defaultValue={command} slotProps={{ htmlInput: { maxLength: 100 }, inputLabel: { shrink: true } }} />
          <Button type="submit">{t('findings.search')}</Button>
        </Stack>
      </Stack>
      <QueryState query={trail}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{t('trail.empty')}</Typography>
            ) : (
              <DataTable
                label={t('system.tabs.trail')}
                rows={page.items}
                rowKey={(item) => String(item.id)}
                columns={[
                  { title: t('trail.at'), cell: (item) => <Time value={item.at} /> },
                  { title: t('trail.actor'), cell: (item) => item.actor },
                  { title: t('trail.command'), cell: (item) => <code>{item.command}</code> },
                  { title: t('trail.subject'), cell: (item) => item.subject },
                  { title: t('trail.channel'), cell: (item) => t(`trail.channels.${item.channel}`) },
                  { title: t('trail.outcome'), cell: (item) => <StatusChip kind="outcome" value={item.outcome} /> },
                ]}
              />
            )}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
    </Stack>
  );
}
