'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { useGetUsage } from '@/lib/generated/api';
import type { BudgetView } from '@/lib/generated/model';

import { CallsSection } from './CallsSection';
import type { TabProps } from './tab';

export function UsageTab({ workspace, run, live, budget }: Readonly<TabProps & { budget: BudgetView }>) {
  const { t, i18n } = useTranslation();
  const usage = useGetUsage(workspace, run.id, { query: { refetchInterval: live, queryKey: ['usage', workspace, run.id, run.status] } });
  // A missing number is not a zero.
  const tokens = (value: number | null) => (value === null ? t('common.unknown') : value.toLocaleString(i18n.language));

  const share = (used: number, limit: number) => t('usage.share', { used: tokens(used), limit: tokens(limit) });

  return (
    <Stack spacing={8}>
      <Section title={t('usage.budget')}>
        <Typography color="textSecondary">{t('usage.budgetHelp')}</Typography>
        <Facts
          items={[
            [t('usage.agent'), budget.agent.model ? `${budget.agent.provider}, ${budget.agent.model}` : budget.agent.provider],
            [t('usage.calls'), share(budget.calls, budget.maxCalls)],
            [t('usage.counted'), share(budget.countedTokens, budget.maxTokens)],
          ]}
        />
      </Section>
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
                  { title: t('usage.model'), cell: (item) => item.model ?? t('usage.notReported') },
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
      <CallsSection workspace={workspace} run={run} live={live} />
    </Stack>
  );
}
