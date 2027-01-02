'use client';

import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import Link from '@mui/material/Link';
import { useTranslation } from 'react-i18next';

import { agentHealth } from '@/lib/agents';
import { useListProviders } from '@/lib/generated/api';

/** What a person has to know before an agent gets the code: whether it answers, and that the code leaves the installation. */
export function AgentNotice({ workspace, provider }: Readonly<{ workspace: string; provider: string }>) {
  const { t } = useTranslation();
  const found = useListProviders().data?.find((item) => item.id === provider);
  const health = found ? agentHealth(found) : null;
  return (
    <>
      {health && health !== 'ready' ? (
        <Alert severity={health === 'off' ? 'error' : 'warning'}>
          {t(`runs.agentState.${health}`, { provider })}{' '}
          <Link component={NextLink} href={`/w/${workspace}/system`} color="inherit">
            {t('runs.showAgents')}
          </Link>
        </Alert>
      ) : null}
      {provider === 'fake' || health === 'off' ? null : <Alert severity="warning">{t('runs.leaves', { provider })}</Alert>}
    </>
  );
}
