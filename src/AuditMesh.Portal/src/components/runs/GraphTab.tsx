'use client';

import { useState } from 'react';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { Filter } from '@/components/design/Filter';
import { PagedTable } from '@/components/design/PagedTable';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetGraph } from '@/lib/generated/api';
import type { LinkView } from '@/lib/generated/model';
import { clusters, compatibilities, filterLinks, layout, linkState, linkStates, maxPictureNodes } from '@/lib/graph';
import { isFinal } from '@/lib/runs';

import { GraphPicture } from './GraphPicture';
import { ImpactSection } from './ImpactSection';
import { LinkDialog } from './LinkDialog';
import type { TabProps } from './tab';

const versions = (link: LinkView) => [link.consumerVersion, link.providerVersion].filter(Boolean).join(' → ');

export function GraphTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const [open, setOpen] = useState<LinkView | null>(null);
  const graph = useGetGraph(workspace, run.id, undefined, { query: { refetchInterval: live, queryKey: ['graph', workspace, run.id, run.status] } });
  const links = graph.data?.links ?? [];
  const types = [...new Set(links.map((link) => link.type))].sort();
  const repository = run.repositories.find((item) => item === params.get('repository'));
  const side = (['consumer', 'provider'] as const).find((item) => item === params.get('side'));
  const type = types.find((item) => item === params.get('type'));
  const state = linkStates.find((item) => item === params.get('link'));
  const compatibility = compatibilities.find((item) => item === params.get('compatibility'));

  return (
    <Stack spacing={8}>
      <Section title={t('graph.title')}>
        <QueryState query={graph}>
          {({ links: all, cycles }) => {
            if (all.length === 0) {
              return <Typography>{isFinal(run.status) ? t('graph.empty') : t('graph.pending')}</Typography>;
            }

            const groups = clusters(all);
            const cluster = groups.find(([first]) => first === params.get('cluster'));
            const shown = filterLinks(all, { repository, side, type, state, compatibility, cluster });
            const nodes = layout(shown).nodes.length;
            return (
              <Stack spacing={4}>
                <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
                  <Filter id="repository" label={t('run.repository')} value={repository ?? ''} onChange={(value) => change({ repository: value, side: value ? (side ?? null) : null, page: null })} options={[['', t('common.all')], ...run.repositories.map((item) => [item, item] as const)]} />
                  <Filter
                    id="side"
                    label={t('graph.direction')}
                    disabled={!repository}
                    value={(repository && side) ?? ''}
                    onChange={(value) => change({ side: value, page: null })}
                    options={[['', t('graph.both')], ['consumer', t('graph.uses')], ['provider', t('graph.usedBy')]]}
                  />
                  <Filter id="type" label={t('graph.type')} value={type ?? ''} onChange={(value) => change({ type: value, page: null })} options={[['', t('common.all')], ...types.map((item) => [item, t(`contract.${item}`)] as const)]} />
                  <Filter id="link" label={t('graph.state')} value={state ?? ''} onChange={(value) => change({ link: value, page: null })} options={[['', t('common.all')], ...linkStates.map((item) => [item, t(`link.${item}`)] as const)]} />
                  <Filter id="compatibility" label={t('graph.compatibility')} value={compatibility ?? ''} onChange={(value) => change({ compatibility: value, page: null })} options={[['', t('common.all')], ...compatibilities.map((item) => [item, t(`compatibility.${item}`)] as const)]} />
                  {groups.length > 1 ? (
                    <Filter
                      id="cluster"
                      label={t('graph.cluster')}
                      value={cluster?.[0] ?? ''}
                      onChange={(value) => change({ cluster: value, page: null })}
                      options={[['', t('common.all')], ...groups.map((ids) => [ids[0]!, t('graph.clusterOf', { first: ids[0], more: ids.length - 1 })] as const)]}
                    />
                  ) : null}
                </Stack>
                <Typography role="status" color="textSecondary">
                  {t('graph.shown', { shown: shown.length, total: all.length })}
                </Typography>
                {nodes > maxPictureNodes ? <Typography>{t('graph.tooLarge')}</Typography> : nodes > 0 ? <GraphPicture links={shown} /> : null}
                {cycles.length > 0 ? (
                  <Typography>
                    {t('graph.cycles')}: {cycles.map((cycle) => cycle.join(' → ')).join('; ')}
                  </Typography>
                ) : null}
                {shown.length === 0 ? null : (
                  <PagedTable
                    name="page"
                    label={t('graph.title')}
                    rows={shown}
                    rowKey={(link) => `${link.consumer} ${link.provider} ${link.type} ${link.contract}`}
                    columns={[
                      { title: t('graph.consumer'), cell: (link) => link.consumer ?? t('graph.outside') },
                      { title: t('graph.provider'), cell: (link) => link.provider ?? t('graph.outside') },
                      { title: t('graph.contract'), cell: (link) => `${link.contract} (${t(`contract.${link.type}`)})` },
                      { title: t('graph.state'), cell: (link) => t(`link.${linkState(link)}`) },
                      { title: t('graph.compatibility'), cell: (link) => t(`compatibility.${link.compatibility}`) },
                      { title: t('graph.versions'), cell: versions },
                      { title: t('graph.note'), cell: (link) => <Reason text={link.note} /> },
                      {
                        title: t('graph.evidence'),
                        cell: (link) => (
                          <Button size="small" onClick={() => setOpen(link)} aria-label={t('graph.showLink', { contract: link.contract, consumer: link.consumer ?? t('graph.outside') })}>
                            {t('graph.show')}
                          </Button>
                        ),
                      },
                    ]}
                  />
                )}
              </Stack>
            );
          }}
        </QueryState>
      </Section>
      {links.length > 0 ? <ImpactSection workspace={workspace} run={run} live={live} /> : null}
      {open ? <LinkDialog link={open} onClose={() => setOpen(null)} /> : null}
    </Stack>
  );
}
