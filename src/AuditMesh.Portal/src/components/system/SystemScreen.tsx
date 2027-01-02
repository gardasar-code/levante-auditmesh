'use client';

import Alert from '@mui/material/Alert';
import Stack from '@mui/material/Stack';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { useQueryParams } from '@/components/design/useQueryParams';
import { useCaller } from '@/components/shell/CallerContext';
import { canAdminister, canManageRuns } from '@/lib/rights';

import { AccessTab } from './AccessTab';
import { AgentsTab } from './AgentsTab';
import { AlertsTab } from './AlertsTab';
import { ConnectionsTab } from './ConnectionsTab';
import { NotificationsTab } from './NotificationsTab';
import { SettingsTab } from './SettingsTab';
import { StateTab } from './StateTab';
import { TrailTab } from './TrailTab';

const open = ['agents', 'settings', 'notifications', 'alerts'];
const tabs = ['agents', 'settings', 'state', 'notifications', 'alerts', 'connections', 'trail', 'access'] as const;

/** Everybody can see how the workspace is set up and whether its agents work, and operators why audits do not go on. The rest is for administrators. */
export function SystemScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const { role } = useCaller();
  const shown = tabs.filter((item) => open.includes(item) || canAdminister(role) || (item === 'state' && canManageRuns(role)));
  const tab = shown.find((item) => item === params.get('tab')) ?? 'agents';
  const closed = tabs.find((item) => item === params.get('tab') && item !== tab);

  return (
    <Stack spacing={4}>
      <Typography variant="h1">{t('system.title')}</Typography>
      <Tabs value={tab} onChange={(_, value: string) => change({ tab: value === 'agents' ? null : value, cursor: null, actor: null, command: null, channel: null, outcome: null, from: null, to: null })} variant="scrollable" aria-label={t('system.sections')}>
        {shown.map((item) => (
          <Tab key={item} value={item} id={`tab-${item}`} aria-controls="system-panel" label={t(`system.tabs.${item}`)} />
        ))}
      </Tabs>
      {closed ? <Alert severity="info">{t(closed === 'state' ? 'system.closedState' : 'system.closed', { tab: t(`system.tabs.${closed}`) })}</Alert> : null}
      <div role="tabpanel" id="system-panel" aria-labelledby={`tab-${tab}`}>
        {tab === 'agents' ? <AgentsTab /> : null}
        {tab === 'connections' ? <ConnectionsTab workspace={workspace} /> : null}
        {tab === 'settings' ? <SettingsTab workspace={workspace} /> : null}
        {tab === 'notifications' ? <NotificationsTab workspace={workspace} /> : null}
        {tab === 'alerts' ? <AlertsTab workspace={workspace} /> : null}
        {tab === 'state' ? <StateTab workspace={workspace} /> : null}
        {tab === 'trail' ? <TrailTab /> : null}
        {tab === 'access' ? <AccessTab /> : null}
      </div>
    </Stack>
  );
}
