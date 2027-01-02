'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import FormControl from '@mui/material/FormControl';
import FormControlLabel from '@mui/material/FormControlLabel';
import FormGroup from '@mui/material/FormGroup';
import FormHelperText from '@mui/material/FormHelperText';
import FormLabel from '@mui/material/FormLabel';
import Radio from '@mui/material/Radio';
import RadioGroup from '@mui/material/RadioGroup';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Filter } from '@/components/design/Filter';
import { QueryState } from '@/components/design/QueryState';
import { agentHealth } from '@/lib/agents';
import { startRun, useGetWorkspace, useListProviders } from '@/lib/generated/api';
import { RunMode, type AgentChoice } from '@/lib/generated/model';

import { AgentNotice } from './AgentNotice';

/**
 * @param only The repositories that are chosen in the beginning. Without it all are.
 * @param rest The audit is meant for what earlier ones have left out. Only the audit of changes skips what they have checked.
 */
export function StartRunDialog({ workspace, only, rest = false, onClose }: Readonly<{ workspace: string; only?: readonly string[]; rest?: boolean; onClose: () => void }>) {
  const { t } = useTranslation();
  const router = useRouter();
  const settings = useGetWorkspace(workspace);
  const [mode, setMode] = useState<RunMode>(rest ? RunMode.incremental : RunMode.full);
  const [agent, setAgent] = useState(0);
  // Null: the person has not changed the choice yet.
  const [picked, setPicked] = useState<readonly string[] | null>(only ?? null);
  // One key for one choice: a repeated request does not start a second audit, a changed one is a new request.
  const [key, setKey] = useState(() => crypto.randomUUID());
  const start = useMutation({
    mutationFn: ({ repositories, choice }: { repositories: string[]; choice?: AgentChoice }) => startRun(workspace, { mode, repositories, agent: choice }, { headers: { 'Idempotency-Key': key } }),
    onSuccess: (run) => router.push(`/w/${workspace}/runs/${run.id}`),
  });
  const providers = useListProviders();
  const busy = start.isPending || start.isSuccess;

  return (
    <Dialog open onClose={busy ? undefined : onClose} fullWidth maxWidth="sm" aria-labelledby="start-title">
      <DialogTitle id="start-title">{t(rest ? 'runs.restTitle' : 'runs.startTitle')}</DialogTitle>
      <QueryState query={settings}>
        {({ repositories, agents }) => {
          const chosenAgent = agents[agent]!;
          const healthOf = (provider: string) => {
            const found = providers.data?.find((item) => item.id === provider);
            return found ? agentHealth(found) : null;
          };
          const health = healthOf(chosenAgent.provider);
          const named = ({ provider, model }: AgentChoice) => {
            const state = healthOf(provider);
            return [model ? `${provider}, ${model}` : provider, ...(state && state !== 'ready' ? [t(`status.agent.${state}`)] : [])].join(' — ');
          };
          const chosen = repositories.map((item) => item.id).filter((id) => !picked || picked.includes(id));
          return (
            <>
              <DialogContent>
                <Stack spacing={4}>
                  <Typography>{t('runs.startHelp')}</Typography>
                  {rest ? <Typography>{t('runs.restHelp')}</Typography> : null}
                  {start.error ? <ErrorMessage error={start.error} /> : null}
                  <FormControl disabled={busy}>
                    <FormLabel id="mode">{t('runs.mode')}</FormLabel>
                    <RadioGroup aria-labelledby="mode" value={mode} onChange={(event) => {
                        setMode(event.target.value as RunMode);
                        setKey(crypto.randomUUID());
                      }}>
                      {Object.values(RunMode).map((item) => (
                        <Box key={item}>
                          <FormControlLabel value={item} control={<Radio slotProps={{ input: { 'aria-describedby': `mode-${item}` } }} />} label={t(`mode.${item}`)} />
                          <FormHelperText id={`mode-${item}`} sx={{ mt: 0, marginInlineStart: 8 }}>{t(`modeHelp.${item}`)}</FormHelperText>
                        </Box>
                      ))}
                    </RadioGroup>
                  </FormControl>
                  {agents.length > 1 ? (
                    <Filter
                      id="agent"
                      label={t('runs.agent')}
                      disabled={busy}
                      value={String(agent)}
                      options={agents.map((item, index) => [String(index), named(item)] as const)}
                      onChange={(value) => {
                        setAgent(Number(value));
                        setKey(crypto.randomUUID());
                      }}
                    />
                  ) : null}
                  <AgentNotice workspace={workspace} provider={chosenAgent.provider} />
                  <FormControl component="fieldset" disabled={busy} error={chosen.length === 0}>
                    <FormLabel component="legend">{t('runs.repositories')}</FormLabel>
                    <FormGroup>
                      {repositories.map(({ id }) => (
                        <FormControlLabel
                          key={id}
                          label={id}
                          control={<Checkbox checked={chosen.includes(id)} onChange={(event) => {
                                setPicked(event.target.checked ? [...chosen, id] : chosen.filter((item) => item !== id));
                                setKey(crypto.randomUUID());
                              }} />}
                        />
                      ))}
                    </FormGroup>
                    {chosen.length === 0 ? <FormHelperText>{t('runs.repositoriesRequired')}</FormHelperText> : null}
                  </FormControl>
                </Stack>
              </DialogContent>
              <DialogActions>
                <Button onClick={onClose} disabled={busy}>
                  {t('common.cancel')}
                </Button>
                <Button variant="contained" loading={busy} loadingPosition="start" disabled={chosen.length === 0 || health === 'off'} onClick={() => start.mutate({ repositories: chosen, choice: agent === 0 ? undefined : chosenAgent })}>
                  {busy ? t('runs.busy') : t('runs.submit')}
                </Button>
              </DialogActions>
            </>
          );
        }}
      </QueryState>
    </Dialog>
  );
}
