'use client';

import NextLink from 'next/link';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useCaller } from '@/components/shell/CallerContext';
import { useListPublications, useListPublishTargets } from '@/lib/generated/api';
import { canTriage } from '@/lib/rights';

import { PlanButton } from './PlanButton';

export function PublicationsScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t, i18n } = useTranslation();
  const caller = useCaller();
  const { params } = useQueryParams();
  const targets = useListPublishTargets(workspace);
  const publications = useListPublications(workspace, { cursor: params.get('cursor') ?? undefined, limit: 25 });

  return (
    <Stack spacing={8}>
      <Stack spacing={3}>
        <Typography variant="h1">{t('publications.title')}</Typography>
        <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
          {t('publications.help')}
        </Typography>
      </Stack>
      <Section title={t('publications.targets')}>
        <QueryState query={targets}>
          {(items) => items.length === 0 ? <Typography>{t('publications.noTargets')}</Typography> : (
            <DataTable
              label={t('publications.targets')}
              rows={items}
              rowKey={(item) => item.id}
              columns={[
                { title: t('publications.target'), cell: (item) => item.id },
                { title: t('publications.destination'), cell: (item) => item.destination },
                { title: t('runs.repositories'), cell: (item) => item.repositories.join(', ') },
                { title: t('publications.minSeverity'), cell: (item) => t(`severity.${item.minSeverity}`) },
                { title: t('publications.state'), cell: (item) => <StatusChip kind="connection" value={item.enabled ? 'enabled' : 'disabled'} /> },
                ...(canTriage(caller.role) ? [{ title: t('publications.plan'), cell: (item: (typeof items)[number]) => <PlanButton workspace={workspace} target={item.id} /> }] : []),
              ]}
            />
          )}
        </QueryState>
      </Section>
      <Section title={t('publications.plans')}>
        <QueryState query={publications}>
          {(page) => (
            <>
              {page.items.length === 0 ? <Typography>{t('publications.empty')}</Typography> : (
                <DataTable
                  label={t('publications.plans')}
                  rows={page.items}
                  rowKey={(item) => item.id}
                  columns={[
                    {
                      title: t('publications.created'),
                      cell: (item) => (
                        <Link component={NextLink} href={`/w/${workspace}/publications/${item.id}`} aria-label={t('publications.open', { time: formatTime(item.createdAt, i18n.language) })}>
                          {formatTime(item.createdAt, i18n.language)}
                        </Link>
                      ),
                    },
                    { title: t('publications.destination'), cell: (item) => item.destination },
                    { title: t('publications.issues'), numeric: true, cell: (item) => item.issues },
                    { title: t('publications.state'), cell: (item) => <StatusChip kind="publication" value={item.state} /> },
                    { title: t('publications.by'), cell: (item) => item.createdBy },
                    { title: t('publications.approvedBy'), cell: (item) => item.approvedBy },
                  ]}
                />
              )}
              <Pager next={page.nextCursor} />
            </>
          )}
        </QueryState>
      </Section>
    </Stack>
  );
}
