'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetGraph } from '@/lib/generated/api';

import type { TabProps } from './tab';

const depth = 5;

/** Which repositories a change can reach. A hint where to look, not a finding. */
export function ImpactSection({ workspace, run }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const changed = run.repositories.find((item) => item === params.get('changed'));
  const graph = useGetGraph(workspace, run.id, { changed, depth }, { query: { enabled: changed !== undefined, queryKey: ['impact', workspace, run.id, run.status, changed] } });

  return (
    <Section title={t('graph.impact')}>
      <Typography color="textSecondary">{t('graph.impactHelp')}</Typography>
      <Stack direction="row">
        <Filter
          id="changed"
          label={t('graph.changed')}
          value={changed ?? ''}
          onChange={(value) => change({ changed: value })}
          options={[['', t('graph.choose')], ...run.repositories.map((item) => [item, item] as const)]}
        />
      </Stack>
      {changed ? (
        <QueryState query={graph}>
          {({ impact }) =>
            impact.length === 0 ? (
              <Typography>{t('graph.noImpact')}</Typography>
            ) : (
              <DataTable
                label={t('graph.impact')}
                rows={impact}
                rowKey={(item) => item.repository}
                columns={[
                  { title: t('graph.consumer'), cell: (item) => item.repository },
                  { title: t('graph.when'), cell: (item) => t(item.afterUpgrade ? 'graph.afterUpgrade' : 'graph.now') },
                  { title: t('graph.distance'), numeric: true, cell: (item) => item.distance },
                ]}
              />
            )
          }
        </QueryState>
      ) : null}
    </Section>
  );
}
