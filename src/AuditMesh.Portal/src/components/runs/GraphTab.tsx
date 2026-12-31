'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { useGetGraph } from '@/lib/generated/api';
import type { LinkView } from '@/lib/generated/model';
import { layout, linkState, maxPictureNodes } from '@/lib/graph';
import { isFinal } from '@/lib/runs';

import { GraphPicture } from './GraphPicture';
import type { TabProps } from './tab';

const versions = (link: LinkView) => [link.consumerVersion, link.providerVersion].filter(Boolean).join(' → ');

export function GraphTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const graph = useGetGraph(workspace, run.id, undefined, { query: { refetchInterval: live, queryKey: ['graph', workspace, run.id, run.status] } });

  return (
    <Section title={t('graph.title')}>
      <QueryState query={graph}>
        {({ links, cycles }) => {
          if (links.length === 0) {
            return <Typography>{isFinal(run.status) ? t('graph.empty') : t('graph.pending')}</Typography>;
          }

          const nodes = layout(links).nodes.length;
          return (
            <Stack spacing={4}>
              {nodes > maxPictureNodes ? <Typography>{t('graph.tooLarge')}</Typography> : nodes > 0 ? <GraphPicture links={links} /> : null}
              {cycles.length > 0 ? (
                <Typography>
                  {t('graph.cycles')}: {cycles.map((cycle) => cycle.join(' → ')).join('; ')}
                </Typography>
              ) : null}
              <DataTable
                label={t('graph.title')}
                rows={links}
                rowKey={(link) => `${link.consumer} ${link.provider} ${link.type} ${link.contract}`}
                columns={[
                  { title: t('graph.consumer'), cell: (link) => link.consumer ?? t('graph.outside') },
                  { title: t('graph.provider'), cell: (link) => link.provider ?? t('graph.outside') },
                  { title: t('graph.contract'), cell: (link) => `${link.contract} (${link.type})` },
                  { title: t('graph.state'), cell: (link) => t(`link.${linkState(link)}`) },
                  { title: t('graph.versions'), cell: versions },
                  { title: t('graph.note'), cell: (link) => <span lang="en">{link.note}</span> },
                ]}
              />
            </Stack>
          );
        }}
      </QueryState>
    </Section>
  );
}
