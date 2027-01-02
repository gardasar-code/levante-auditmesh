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
import { useListAlertImports } from '@/lib/generated/api';

/** What a CI has uploaded, and what was not used of it. */
export function AlertsTab({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const { params } = useQueryParams();
  const imports = useListAlertImports(workspace, { cursor: params.get('cursor') ?? undefined, limit: 50 });

  return (
    <Stack spacing={4}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('imports.help')}
      </Typography>
      <QueryState query={imports}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{t('imports.empty')}</Typography>
            ) : (
              <DataTable
                label={t('system.tabs.alerts')}
                cardsBelow="lg"
                rows={page.items}
                rowKey={(item) => item.id}
                columns={[
                  { title: t('imports.at'), cell: (item) => <Time value={item.createdAt} /> },
                  { title: t('imports.tool'), cell: (item) => (item.tool ? [item.tool, item.toolVersion].filter(Boolean).join(' ') : t('common.unknown')) },
                  { title: t('imports.repository'), cell: (item) => <>{item.repository}, <code>{item.commit.slice(0, 12)}</code></> },
                  {
                    title: t('imports.status'),
                    cell: (item) => (
                      <Stack spacing={1} sx={{ alignItems: 'start' }}>
                        <StatusChip kind="import" value={item.status} />
                        {item.reason ? <Reason text={item.reason} /> : null}
                      </Stack>
                    ),
                  },
                  { title: t('imports.kept'), cell: (item) => t('imports.keptOf', { kept: item.kept, total: item.total }) },
                  { title: t('imports.rest'), cell: (item) => (item.duplicates + item.ignored + item.unusable > 0 ? t('imports.restCounts', { duplicates: item.duplicates, ignored: item.ignored, unusable: item.unusable }) : null) },
                  { title: t('imports.by'), cell: (item) => `${item.createdBy} (${item.source})` },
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
