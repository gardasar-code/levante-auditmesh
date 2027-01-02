'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useListNotifications } from '@/lib/generated/api';
import { ApiError } from '@/lib/request';

/** Whether a message has arrived. Its text is not here: it holds only numbers, states and links. */
export function NotificationsTab({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const { params } = useQueryParams();
  const messages = useListNotifications(workspace, { cursor: params.get('cursor') ?? undefined, limit: 50 });
  // The workspace itself is visible, so this answer means: only a part of it.
  const limited = messages.error instanceof ApiError && (messages.error.status === 403 || messages.error.status === 404);

  return (
    <Stack spacing={4}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('notifications.help')}
      </Typography>
      {limited ? (
        <Typography>{t('notifications.limited')}</Typography>
      ) : (
        <QueryState query={messages}>
          {(page) => (
            <>
              {page.items.length === 0 ? (
                <Typography>{t('notifications.empty')}</Typography>
              ) : (
                <DataTable
                  label={t('system.tabs.notifications')}
                  cardsBelow="md"
                  rows={page.items}
                  rowKey={(item) => item.id}
                  columns={[
                    { title: t('notifications.at'), cell: (item) => <Time value={item.createdAt} seconds /> },
                    { title: t('notifications.event'), cell: (item) => t(`notifications.events.${item.event}`) },
                    { title: t('notifications.target'), cell: (item) => item.target },
                    { title: t('notifications.status'), cell: (item) => <StatusChip kind="delivery" value={item.status} /> },
                    { title: t('notifications.attempts'), numeric: true, cell: (item) => item.attempts },
                    { title: t('notifications.finished'), cell: (item) => (item.finishedAt ? <Time value={item.finishedAt} seconds /> : null) },
                    { title: t('notifications.reason'), cell: (item) => (item.reason ? <Reason text={item.reason} /> : null) },
                  ]}
                />
              )}
              <Pager next={page.nextCursor} />
            </>
          )}
        </QueryState>
      )}
    </Stack>
  );
}
