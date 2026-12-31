'use client';

import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { useGetUsage } from '@/lib/generated/api';

import type { TabProps } from './tab';

export function UsageTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t, i18n } = useTranslation();
  const usage = useGetUsage(workspace, run.id, { query: { refetchInterval: live, queryKey: ['usage', workspace, run.id, run.status] } });
  // A missing number is not a zero.
  const tokens = (value: number | null) => (value === null ? t('common.unknown') : value.toLocaleString(i18n.language));

  return (
    <Section title={t('usage.title')}>
      <Typography color="textSecondary">{t('usage.help')}</Typography>
      <QueryState query={usage}>
        {(items) =>
          items.length === 0 ? (
            <Typography>{t('usage.empty')}</Typography>
          ) : (
            <DataTable
              label={t('usage.title')}
              rows={items}
              rowKey={(item) => `${item.provider} ${item.model} ${item.stage}`}
              columns={[
                { title: t('usage.provider'), cell: (item) => item.provider },
                { title: t('usage.model'), cell: (item) => item.model ?? t('common.unknown') },
                { title: t('usage.stage'), cell: (item) => t(`stage.${item.stage}`) },
                { title: t('usage.calls'), numeric: true, cell: (item) => item.calls },
                { title: t('usage.failed'), numeric: true, cell: (item) => item.failedCalls },
                { title: t('usage.input'), numeric: true, cell: (item) => tokens(item.inputTokens) },
                { title: t('usage.output'), numeric: true, cell: (item) => tokens(item.outputTokens) },
                { title: t('usage.withoutUsage'), numeric: true, cell: (item) => item.callsWithoutUsage },
                { title: t('usage.estimate'), numeric: true, cell: (item) => tokens(item.estimatedTokens) },
              ]}
            />
          )
        }
      </QueryState>
    </Section>
  );
}
