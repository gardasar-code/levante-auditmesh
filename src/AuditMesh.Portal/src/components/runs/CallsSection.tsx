'use client';

import { useState } from 'react';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { duration, Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useCaller } from '@/components/shell/CallerContext';
import { useListExecutions } from '@/lib/generated/api';
import type { ExecutionView } from '@/lib/generated/model';
import { canAdminister } from '@/lib/rights';

import { ExchangeDialog } from './ExchangeDialog';
import { PartName } from './PartName';
import type { TabProps } from './tab';

/** Every call on its own: which step asked, who answered, how long it took and why it failed. */
export function CallsSection({ workspace, run, live }: Readonly<TabProps>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const caller = useCaller();
  const [open, setOpen] = useState<string | null>(null);
  const failed = params.get('failed') === 'true';
  const cursor = params.get('cursor') ?? undefined;
  const calls = useListExecutions(workspace, run.id, { failed: failed || undefined, cursor, limit: 50 }, { query: { refetchInterval: live, queryKey: ['calls', workspace, run.id, run.status, failed, cursor] } });
  const tokens = (value: number | null) => (value === null ? t('common.unknown') : value.toLocaleString(i18n.language));

  return (
    <Section title={t('usage.each')}>
      <Stack direction="row">
        <Filter id="failed" label={t('usage.show')} value={failed ? 'true' : ''} onChange={(value) => change({ failed: value, cursor: null })} options={[['', t('common.all')], ['true', t('usage.onlyFailed')]]} />
      </Stack>
      <QueryState query={calls}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{failed ? t('usage.noneFailed') : t('usage.empty')}</Typography>
            ) : (
              <DataTable
                label={t('usage.each')}
                rows={page.items}
                rowKey={(item) => item.id}
                columns={[
                  { title: t('work.started'), cell: (item) => <Time value={item.startedAt} /> },
                  { title: t('usage.stage'), cell: (item) => t(`stage.${item.stage}`) },
                  { title: t('work.task'), cell: (item) => <PartName workspace={workspace} part={item.task} /> },
                  ...(canAdminister(caller.role) && page.items.some((item) => item.kept)
                    ? [{
                        title: t('exchange.column'),
                        cell: (item: ExecutionView) => (item.kept ? (
                          <Button size="small" onClick={() => setOpen(item.id)} aria-label={t('exchange.showOf', { task: item.task, stage: t(`stage.${item.stage}`) })}>
                            {t('exchange.show')}
                          </Button>
                        ) : null),
                      }]
                    : []),
                  { title: t('usage.agent'), cell: (item) => (item.model ? `${item.provider}, ${item.model}` : item.provider) },
                  { title: t('usage.prompt'), cell: (item) => `${item.prompt} ${item.promptVersion}` },
                  { title: t('work.duration'), numeric: true, cell: (item) => (item.finishedAt ? duration(item.startedAt, item.finishedAt, 0) : t('work.noEnd')) },
                  { title: t('usage.input'), numeric: true, cell: (item) => tokens(item.inputTokens) },
                  { title: t('usage.output'), numeric: true, cell: (item) => tokens(item.outputTokens) },
                  { title: t('coverage.result'), cell: (item) => (item.failure ? t(`agents.failures.${item.failure}`) : item.finishedAt ? t('usage.answered') : t('common.unknown')) },
                ]}
              />
            )}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
      {open ? <ExchangeDialog workspace={workspace} run={run.id} call={open} onClose={() => setOpen(null)} /> : null}
    </Section>
  );
}
