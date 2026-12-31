'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { Time } from '@/components/design/Time';
import { useGetAccess } from '@/lib/generated/api';

import { formatBytes } from './StateTab';

export function AccessTab() {
  const { t, i18n } = useTranslation();
  const access = useGetAccess();

  return (
    <QueryState query={access}>
      {({ principals, mcp }) => (
        <Stack spacing={6}>
          <Section title={t('access.principals')}>
            <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
              {t('access.help')}
            </Typography>
            <DataTable
              label={t('access.principals')}
              rows={principals}
              rowKey={(item) => `${item.kind} ${item.name}`}
              columns={[
                { title: t('access.name'), cell: (item) => item.name },
                { title: t('access.kind'), cell: (item) => t(`access.kinds.${item.kind}`) },
                { title: t('access.role'), cell: (item) => t(`role.${item.role}`) },
                { title: t('access.where'), cell: (item) => item.grants.map(({ workspace, repositories }) => (repositories.length > 0 ? `${workspace}: ${repositories.join(', ')}` : workspace)).join('; ') },
                { title: t('access.expires'), cell: (item) => (item.expiresAt ? <Time value={item.expiresAt} /> : t('access.never')) },
                { title: t('access.tools'), cell: (item) => item.mcpTools.map((tool) => (item.approvalTools.includes(tool) ? t('access.withApproval', { tool }) : tool)).join(', ') || t('common.none') },
              ]}
            />
          </Section>
          <Section title={t('access.mcp')}>
            <Facts
              items={[
                [t('access.path'), <code key="path">{mcp.path}</code>],
                [t('access.writes'), t(mcp.allowWriteTools ? 'access.writesOn' : 'access.writesOff')],
                [t('access.rate'), mcp.requestsPerMinute],
                [t('access.size'), formatBytes(mcp.maxResultBytes, i18n.language)],
                [t('access.authority'), mcp.authority ?? t('common.none')],
              ]}
            />
          </Section>
        </Stack>
      )}
    </QueryState>
  );
}
