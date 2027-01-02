'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { StatusChip } from '@/components/design/StatusChip';
import { formatTime, Time } from '@/components/design/Time';
import { useCaller } from '@/components/shell/CallerContext';
import { agentHealth } from '@/lib/agents';
import { rollBackProvider, updateProvider, useListProviders } from '@/lib/generated/api';
import type { ProviderView } from '@/lib/generated/model';
import { canAdminister } from '@/lib/rights';

export function AgentsTab() {
  const { t } = useTranslation();
  const providers = useListProviders({ query: { refetchInterval: (query) => (query.state.data?.some((item) => item.capabilities?.runtime?.updating) ? 3_000 : 30_000) } });

  return (
    <Stack spacing={6}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('agents.help')}
      </Typography>
      <QueryState query={providers}>
        {(items) => (
          <Stack spacing={8}>
            {items.map((item) => (
              <Agent key={item.id} agent={item} />
            ))}
          </Stack>
        )}
      </QueryState>
    </Stack>
  );
}

/** The limits of a day begin again at midnight in UTC. */
const nextDay = () => {
  const now = new Date();
  return new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate() + 1)).toISOString();
};

function Agent({ agent }: Readonly<{ agent: ProviderView }>) {
  const { t, i18n } = useTranslation();
  const administers = canAdminister(useCaller().role);
  const { capabilities, limits, pause, today } = agent;
  const runtime = capabilities?.runtime;
  const number = new Intl.NumberFormat(i18n.language);
  const limit = (used: number | undefined, most: number | undefined) =>
    used === undefined ? number.format(most ?? 0) : t('usage.share', { used: number.format(used), limit: number.format(most ?? 0) });

  const state = [t('agents.state'), <StatusChip key="state" kind="agent" value={agentHealth(agent)} />] as const;
  const help = agentHealth(agent) === 'unavailable' && agent.kind !== 'builtIn' ? <Alert severity="warning" sx={{ maxWidth: 640 }}>{t(`agents.unreachable.${agent.kind}`)}</Alert> : null;
  // Shown before somebody switches the agent on, not only when it fails.
  const traits = [
    [t('agents.kind'), t(`agents.kindOf.${agent.kind}`)],
    ...(agent.gaps.length > 0
      ? [
          [
            t('agents.gaps'),
            <Box key="gaps" component="ul" sx={{ m: 0, pl: 4, maxWidth: '65ch' }}>
              {agent.gaps.map((gap) => (
                <li key={gap}>{t(`agents.gapOf.${gap}`)}</li>
              ))}
            </Box>,
          ] as const,
        ]
      : []),
  ] as const;
  // It may have been switched off today: then its calls still matter.
  if (!agent.enabled && !today?.calls) {
    return (
      <Section title={agent.id}>
        <Facts items={[state, ...traits]} />
      </Section>
    );
  }

  return (
    <Section title={agent.id}>
      {help}
      <Facts
        items={[
          state,
          ...(pause
            ? [[t('agents.pause'), `${t(`agents.failures.${pause.reason}`)} ${pause.retryAt ? t('agents.retryAt', { time: formatTime(pause.retryAt, i18n.language) }) : t('agents.retryNext')}`] as const]
            : []),
          ...traits,
          [t('agents.version'), capabilities?.version ?? t('common.unknown')],
          ...(runtime?.updating ? [[t('agents.updating'), runtime.updating] as const] : []),
          ...(runtime ? ([[t('agents.previous'), runtime.previous ?? t('common.none')], [t('agents.policy'), <code key="policy">{runtime.policy}</code>]] as const) : []),
          [t('agents.concurrent'), number.format(limits.maxConcurrent ?? 0)],
          [t(today ? 'agents.callsToday' : 'agents.callsPerDay'), limit(today?.calls, limits.maxCallsPerDay)],
          [t(today ? 'agents.tokensToday' : 'agents.tokensPerDay'), limit(today?.countedTokens, limits.maxTokensPerDay)],
          ...(limits.contextTokens ? [[t('agents.contextTokens'), number.format(limits.contextTokens)] as const] : []),
          ...(today
            ? ([
                [t('agents.reported'), today.reportedTokens === null ? t('common.unknown') : number.format(today.reportedTokens)],
                [t('usage.withoutUsage'), number.format(today.callsWithoutUsage)],
              ] as const)
            : []),
        ]}
      />
      {today && agent.kind !== 'builtIn' ? <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>{t('agents.limitHelp', { time: formatTime(nextDay(), i18n.language) })}</Typography> : null}
      {/* The fake agent calls nobody. */}
      {today && today.callsWithoutUsage > 0 && agent.id !== 'fake' ? <Alert severity="info">{t('agents.incomplete')}</Alert> : null}
      {administers && runtime ? <Versions agent={agent.id} previous={runtime.previous} updating={runtime.updating !== null} /> : null}
      {runtime && runtime.events.length > 0 ? (
        <DataTable
          label={t('agents.events', { agent: agent.id })}
          rows={runtime.events}
          rowKey={(item) => `${item.at} ${item.kind} ${item.version}`}
          columns={[
            { title: t('agents.at'), cell: (item) => <Time value={item.at} /> },
            // Kinds come as texts of the executor, which can be newer than the portal.
            { title: t('agents.event'), cell: (item) => t(`agents.kinds.${item.kind}` as 'agents.kinds.failed', { defaultValue: item.kind }) },
            { title: t('agents.version'), cell: (item) => item.version ?? t('common.unknown') },
            { title: t('agents.detail'), cell: (item) => <Typography lang="en" sx={{ overflowWrap: 'anywhere' }}>{item.detail}</Typography> },
          ]}
        />
      ) : null}
    </Section>
  );
}

type Asked = 'update' | 'rollback';

function Versions({ agent, previous, updating }: Readonly<{ agent: string; previous: string | null; updating: boolean }>) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const [asked, setAsked] = useState<Asked | null>(null);
  const [version, setVersion] = useState('');
  const act = useMutation({
    mutationFn: (what: Asked) => {
      const options = { headers: { 'Idempotency-Key': crypto.randomUUID() } };
      return what === 'update' ? updateProvider(agent, { version: version.trim() || null }, options) : rollBackProvider(agent, options);
    },
    onSettled: async () => {
      setAsked(null);
      await client.invalidateQueries();
    },
  });

  return (
    <>
      {act.error ? <ErrorMessage error={act.error} refused={t('agents.refused')} /> : null}
      {act.isSuccess && act.variables === 'update' ? <Alert severity="info" role="status">{t('agents.accepted')}</Alert> : null}
      <Stack direction="row" spacing={2}>
        <Button variant="outlined" disabled={updating} onClick={() => setAsked('update')} aria-label={t('agents.updateOf', { agent })}>
          {t('agents.update')}
        </Button>
        {previous ? (
          <Button variant="outlined" disabled={updating} onClick={() => setAsked('rollback')} aria-label={t('agents.rollbackOf', { agent })}>
            {t('agents.rollback')}
          </Button>
        ) : null}
      </Stack>
      <Dialog open={asked !== null} onClose={() => setAsked(null)} aria-labelledby={`version-${agent}`}>
        <DialogTitle id={`version-${agent}`}>{t(asked === 'rollback' ? 'agents.rollbackOf' : 'agents.updateOf', { agent })}</DialogTitle>
        <DialogContent>
          {asked === 'rollback' ? (
            <Typography>{t('agents.rollbackText', { version: previous })}</Typography>
          ) : (
            <Stack spacing={4}>
              <Typography>{t('agents.updateText')}</Typography>
              <TextField id="agent-version" variant="standard" label={t('agents.wanted')} helperText={t('agents.wantedHelp')} value={version} onChange={(event) => setVersion(event.target.value)} />
            </Stack>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setAsked(null)}>{t('common.cancel')}</Button>
          <Button variant="contained" loading={act.isPending} onClick={() => act.mutate(asked!)}>
            {t(asked === 'rollback' ? 'agents.rollback' : 'agents.update')}
          </Button>
        </DialogActions>
      </Dialog>
    </>
  );
}
