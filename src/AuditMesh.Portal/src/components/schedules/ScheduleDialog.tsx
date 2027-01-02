'use client';

import { useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Autocomplete from '@mui/material/Autocomplete';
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
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Filter } from '@/components/design/Filter';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { AgentNotice } from '@/components/runs/AgentNotice';
import { dayName, days, formatIn, frequencies, ownTimeZone, readCron, toCron, type Day, type Frequency } from '@/lib/cron';
import { saveSchedule, useGetWorkspace, usePreviewSchedule } from '@/lib/generated/api';
import { RunMode, type ScheduleView } from '@/lib/generated/model';

/** Targets of the list. A group has a prefix, so its name cannot be one of the other two. */
const everything = 'all';
const chosen = 'chosen';
const groupPrefix = 'group:';
const validId = /^[a-z0-9]([a-z0-9-]{0,62}[a-z0-9])?$/;

function begin(schedule: ScheduleView | null) {
  const plan = readCron(schedule?.cron ?? '0 0 2 * * ?');
  return {
    id: schedule?.id ?? '',
    mode: schedule?.mode ?? RunMode.incremental,
    target: schedule?.group ? groupPrefix + schedule.group : schedule?.repositories.length ? chosen : everything,
    repositories: schedule?.repositories ?? [],
    frequency: (plan?.frequency ?? 'custom') as Frequency,
    time: plan?.time ?? '02:00',
    day: plan?.day ?? ('MON' as Day),
    cron: schedule?.cron ?? '0 0 2 * * ?',
    timeZone: schedule?.timeZone ?? ownTimeZone(),
    // One key for one content: a repeated request saves nothing twice, a changed one is a new request.
    key: crypto.randomUUID(),
  };
}

export function ScheduleDialog({ workspace, schedule, onClose }: Readonly<{ workspace: string; schedule: ScheduleView | null; onClose: () => void }>) {
  const { t, i18n } = useTranslation();
  const client = useQueryClient();
  const settings = useGetWorkspace(workspace);
  const fields = useRef<HTMLDivElement>(null);
  const [checked, setChecked] = useState(false);
  const [form, setForm] = useState(() => begin(schedule));
  const change = (changes: Partial<typeof form>) => setForm({ ...form, ...changes, key: crypto.randomUUID() });

  const cron = form.frequency === 'custom' ? form.cron.trim() : form.time ? toCron({ frequency: form.frequency, time: form.time, day: form.day }) : '';
  const preview = usePreviewSchedule(workspace, { cron, timeZone: form.timeZone }, { query: { enabled: cron !== '' } });
  const save = useMutation({
    mutationFn: () => saveSchedule(
      workspace,
      form.id,
      {
        mode: form.mode, cron, timeZone: form.timeZone, group: form.target.startsWith(groupPrefix) ? form.target.slice(groupPrefix.length) : null,
        repositories: form.target === chosen ? form.repositories : [], expectedVersion: schedule?.version ?? null,
      },
      { headers: { 'Idempotency-Key': form.key } },
    ),
    onSuccess: async () => {
      await client.invalidateQueries();
      onClose();
    },
  });
  const busy = save.isPending;
  const idWrong = (checked || form.id !== '') && !validId.test(form.id);
  const nothingChosen = form.target === chosen && form.repositories.length === 0;
  const { data: found } = preview;
  const ready = validId.test(form.id) && !nothingChosen && found !== undefined && found.next.length > 0 && !found.tooOften;

  const submit = () => {
    setChecked(true);
    if (ready) {
      save.mutate();
      return;
    }

    // A button that cannot be pressed says nothing. The first wrong field does.
    const wrong = !validId.test(form.id) ? '#schedule-id' : nothingChosen ? 'fieldset input' : form.frequency === 'custom' ? '#schedule-cron' : '#schedule-time';
    fields.current?.querySelector<HTMLElement>(wrong)?.focus();
  };

  return (
    <Dialog open onClose={busy ? undefined : onClose} fullWidth maxWidth="sm" aria-labelledby="schedule-title">
      <DialogTitle id="schedule-title">{schedule ? t('schedules.editTitle', { id: schedule.id }) : t('schedules.createTitle')}</DialogTitle>
      <QueryState query={settings}>
        {({ repositories, groups, agents }) => (
          <>
            <DialogContent>
              <Stack ref={fields} spacing={5}>
                {save.error ? <ErrorMessage error={save.error} /> : null}
                {/* A schedule has no agent of its own: the first one of the settings works. */}
                <Typography>{t('schedules.agent', { agent: [agents[0]!.provider, agents[0]!.model].filter(Boolean).join(', ') })}</Typography>
                <AgentNotice workspace={workspace} provider={agents[0]!.provider} />
                {schedule ? null : (
                  <TextField
                    id="schedule-id" variant="standard" required autoFocus disabled={busy} label={t('schedules.name')} value={form.id} error={idWrong} helperText={t('schedules.nameHelp')}
                    onChange={(event) => change({ id: event.target.value })}
                  />
                )}
                <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
                  <Filter
                    id="schedule-mode" label={t('runs.mode')} disabled={busy} value={form.mode} help={t(`modeHelp.${form.mode}`)} onChange={(value) => change({ mode: value as RunMode })}
                    options={Object.values(RunMode).map((item) => [item, t(`mode.${item}`)] as const)}
                  />
                  <Filter
                    id="schedule-target" label={t('schedules.what')} disabled={busy} value={form.target} onChange={(value) => change({ target: value })}
                    options={[[everything, t('schedules.everything')], ...groups.map((item) => [groupPrefix + item.id, t('schedules.group', { id: item.id })] as const), [chosen, t('schedules.chosen')]]}
                  />
                </Stack>
                {form.target === chosen ? (
                  <FormControl component="fieldset" disabled={busy} error={nothingChosen}>
                    <FormLabel component="legend">{t('runs.repositories')}</FormLabel>
                    <FormGroup>
                      {repositories.map(({ id }) => (
                        <FormControlLabel
                          key={id}
                          label={id}
                          control={<Checkbox checked={form.repositories.includes(id)} onChange={(event) => change({ repositories: event.target.checked ? [...form.repositories, id] : form.repositories.filter((item) => item !== id) })} />}
                        />
                      ))}
                    </FormGroup>
                    {nothingChosen ? <FormHelperText>{t('runs.repositoriesRequired')}</FormHelperText> : null}
                  </FormControl>
                ) : null}
                <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
                  <Filter
                    id="schedule-frequency" label={t('schedules.when')} disabled={busy} value={form.frequency}
                    // The expression begins with what was chosen before.
                    onChange={(value) => change({ frequency: value as Frequency, cron: cron || form.cron })}
                    options={frequencies.map((item) => [item, t(`schedules.frequencies.${item}`)] as const)}
                  />
                  {form.frequency === 'weekly' ? (
                    <Filter
                      id="schedule-day" label={t('schedules.day')} disabled={busy} value={form.day} onChange={(value) => change({ day: value as Day })}
                      options={days.map((item) => [item, dayName(item, i18n.language)] as const)}
                    />
                  ) : null}
                  {form.frequency === 'custom' ? null : (
                    <TextField
                      id="schedule-time" type="time" variant="standard" disabled={busy} label={t('schedules.time')} value={form.time} onChange={(event) => change({ time: event.target.value })}
                      slotProps={{ inputLabel: { shrink: true } }}
                    />
                  )}
                </Stack>
                {form.frequency === 'custom' ? (
                  <TextField
                    id="schedule-cron" variant="standard" disabled={busy} label={t('schedules.cron')} value={form.cron} error={found?.cronValid === false}
                    helperText={found?.cronValid === false ? t('schedules.cronWrong') : t('schedules.cronHelp')} onChange={(event) => change({ cron: event.target.value })}
                    slotProps={{ htmlInput: { spellCheck: false, maxLength: 120 } }}
                  />
                ) : null}
                <Autocomplete
                  id="schedule-zone" disabled={busy} disableClearable value={form.timeZone} onChange={(_, value) => change({ timeZone: value })}
                  options={[...new Set(['Etc/UTC', form.timeZone, ...Intl.supportedValuesOf('timeZone')])]}
                  renderInput={(params) => <TextField {...params} variant="standard" label={t('schedules.timeZone')} />}
                />
                <Section title={t('schedules.preview')}>
                  {cron === '' ? <Typography>{t('schedules.noTime')}</Typography> : <QueryState query={preview}>{(result) => <Preview {...result} timeZone={form.timeZone} />}</QueryState>}
                </Section>
              </Stack>
            </DialogContent>
            <DialogActions>
              <Button onClick={onClose} disabled={busy}>
                {t('common.cancel')}
              </Button>
              <Button variant="contained" loading={busy} loadingPosition="start" disabled={cron !== '' && preview.isPending} onClick={submit}>
                {t('schedules.save')}
              </Button>
            </DialogActions>
          </>
        )}
      </QueryState>
    </Dialog>
  );
}

function Preview({ next, tooOften, cronValid, timeZoneValid, timeZone }: Readonly<{ next: string[]; tooOften: boolean; cronValid: boolean; timeZoneValid: boolean; timeZone: string }>) {
  const { t, i18n } = useTranslation();
  const own = ownTimeZone();
  if (next.length === 0 || tooOften) {
    return <Alert severity="error">{t(!cronValid ? 'schedules.cronWrong' : !timeZoneValid ? 'schedules.zoneWrong' : tooOften ? 'schedules.tooOften' : 'schedules.noMoment')}</Alert>;
  }

  return (
    <Stack component="ol" spacing={2} sx={{ m: 0, pl: 5 }}>
      {next.map((moment) => (
        <li key={moment}>
          <time dateTime={moment}>{formatIn(moment, i18n.language, timeZone)}</time>
          {own === timeZone ? null : <Typography color="textSecondary">{t('schedules.yourTime', { time: formatIn(moment, i18n.language, own) })}</Typography>}
        </li>
      ))}
    </Stack>
  );
}
