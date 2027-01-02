'use client';

import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { useGetWorkspaceSettings } from '@/lib/generated/api';
import type { AgentChoice, SettingsView } from '@/lib/generated/model';
import { useProfileName } from '@/lib/profiles';

export function SettingsTab({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const settings = useGetWorkspaceSettings(workspace);
  return (
    <Stack spacing={6}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('settings.help')}
      </Typography>
      <QueryState query={settings}>{(data) => <Settings settings={data} />}</QueryState>
    </Stack>
  );
}

function Settings({ settings }: Readonly<{ settings: SettingsView }>) {
  const { t, i18n } = useTranslation();
  const profileName = useProfileName();
  const number = (value: number | undefined) => (value === undefined ? t('common.unknown') : value.toLocaleString(i18n.language));
  const kilobytes = (value: number | undefined) => t('settings.kilobytes', { size: number(value === undefined ? undefined : Math.round(value / 1024)) });
  const agent = ({ provider, model }: AgentChoice) => (model ? `${provider}, ${model}` : provider);
  const { limits, repositories, alertSources, notifications, webhooks } = settings;
  const where = (ids: readonly string[]) => (ids.length === 0 ? t('settings.everywhere') : ids.join(', '));
  const state = (enabled: boolean | undefined) => t(enabled ? 'settings.on' : 'settings.off');

  return (
    <Stack spacing={8}>
      <Section title={t('settings.repositories')}>
        <DataTable
          label={t('settings.repositories')}
          cardsBelow="lg"
          rows={repositories}
          rowKey={(item) => item.id}
          columns={[
            { title: t('settings.repository'), cell: (item) => <>{item.id}, <code>{item.branch}</code></> },
            { title: t('settings.profiles'), cell: (item) => item.profiles.map(profileName).join(', ') },
            { title: t('settings.exclude'), cell: (item) => (item.exclude.length === 0 ? t('settings.nothing') : item.exclude.map((pattern) => <code key={pattern} style={{ display: 'block' }}>{pattern}</code>)) },
            { title: t('settings.tests'), cell: (item) => item.tests ?? t('settings.noTests') },
            { title: t('settings.repairs'), cell: (item) => t(item.publishesRepairs ? 'settings.repairsPublished' : item.repairs ? 'settings.repairsRead' : 'settings.noRepairs') },
          ]}
        />
      </Section>
      <Section title={t('settings.limits')}>
        <Facts
          items={[
            [t('settings.maxUnits'), number(limits.maxUnits)],
            [t('settings.maxCalls'), number(limits.maxCalls)],
            [t('settings.maxTokens'), number(limits.maxTokens)],
            [t('settings.maxFiles'), number(limits.maxFiles)],
            [t('settings.maxFileBytes'), kilobytes(limits.maxFileBytes)],
            [t('settings.maxUnitBytes'), kilobytes(limits.maxUnitBytes)],
            [t('settings.evidenceDays'), t('settings.days', { count: settings.evidenceDays })],
            [t('settings.exchangeDays'), settings.exchangeDays > 0 ? t('settings.days', { count: settings.exchangeDays }) : t('settings.notKept')],
          ]}
        />
      </Section>
      <Section title={t('settings.agents')}>
        <Facts
          items={[
            [t('settings.analysis'), agent(settings.agent)],
            ...settings.profileAgents.map((item) => [t('settings.analysisOf', { profile: profileName(item.profile) }), agent(item.agent)] as const),
            [t('settings.verification'), settings.verification ? agent(settings.verification) : t('settings.sameAgent')],
          ]}
        />
      </Section>
      {notifications.length + webhooks.length + alertSources.length > 0 ? (
        <Section title={t('settings.outside')}>
          <DataTable
            label={t('settings.outside')}
            cardsBelow="md"
            rows={[
              ...notifications.map((item) => ({ id: item.id, kind: 'message' as const, enabled: item.enabled, what: item.events.map((event) => t(`notifications.events.${event}`)).join(', '), repositories: item.repositories })),
              ...webhooks.map((item) => ({
                id: item.id, kind: 'webhook' as const, enabled: item.enabled, repositories: [item.repository],
                what: [...item.events.map((event) => t(`settings.webhookEvents.${event}`)), t('settings.perDay', { count: item.maxRunsPerDay }), ...(item.forks ? [t('settings.forks')] : [])].join(', '),
              })),
              ...alertSources.map((item) => ({ id: item.id, kind: 'alerts' as const, enabled: item.enabled, what: item.tools.join(', '), repositories: item.repositories })),
            ]}
            rowKey={(item) => `${item.kind}/${item.id}`}
            columns={[
              { title: t('settings.name'), cell: (item) => item.id },
              { title: t('settings.kind'), cell: (item) => t(`settings.kinds.${item.kind}`) },
              { title: t('settings.state'), cell: (item) => state(item.enabled) },
              { title: t('settings.what'), cell: (item) => item.what },
              { title: t('settings.where'), cell: (item) => where(item.repositories) },
            ]}
          />
        </Section>
      ) : null}
    </Stack>
  );
}
