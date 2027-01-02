'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import FormControl from '@mui/material/FormControl';
import FormControlLabel from '@mui/material/FormControlLabel';
import FormHelperText from '@mui/material/FormHelperText';
import FormLabel from '@mui/material/FormLabel';
import Radio from '@mui/material/Radio';
import RadioGroup from '@mui/material/RadioGroup';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Section } from '@/components/design/Section';
import { useResult } from '@/components/design/useResult';
import { triageFinding } from '@/lib/generated/api';
import type { FindingEventView, FindingView } from '@/lib/generated/model';
import { ApiError } from '@/lib/request';

const decisions = ['open', 'acceptedRisk', 'falsePositive', 'suppressed'] as const;
type Decision = (typeof decisions)[number];

const hasEnd = (decision: Decision | null) => decision === 'acceptedRisk' || decision === 'suppressed';

/** The end of the chosen day where the person is. */
const endOfDay = (day: string) => new Date(`${day}T23:59:59`).toISOString();

/** @param last The newest entry of the history: who changed the finding while this form was being filled in. */
export function TriageForm({ workspace, finding, last }: Readonly<{ workspace: string; finding: FindingView; last: FindingEventView | undefined }>) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const [seen, setSeen] = useState(finding.version);
  const [chosen, setChosen] = useState<Decision | null>(null);
  const [reason, setReason] = useState('');
  const [until, setUntil] = useState('');
  const [refusedDay, setRefusedDay] = useState('');
  const [checked, setChecked] = useState(false);
  const { result, tell } = useResult();
  // A risk that is accepted already can get another end or reason. An open finding stays open when a person agrees with it.
  const offered = decisions.filter((item) => item !== finding.status || hasEnd(item) || item === 'open');
  const unsettled = finding.status === 'open' || finding.status === 'regressed';
  const nameOf = (item: Decision) => {
    if (item === 'open' && unsettled) {
      return t(finding.decision?.kind === 'defect' ? 'triage.againDefect' : 'triage.agree');
    }

    return t(item === finding.status ? 'triage.again' : `triage.options.${item}`);
  };
  const decision = chosen && offered.includes(chosen) ? chosen : null;
  const overtaken = finding.version !== seen && (chosen !== null || reason !== '');
  const past = hasEnd(decision) && until !== '' && until === refusedDay;
  const save = useMutation({
    mutationFn: (status: Decision) =>
      triageFinding(
        workspace,
        finding.id,
        { status, reason: reason.trim(), expectedVersion: finding.version, expiresAt: hasEnd(status) && until ? endOfDay(until) : null },
        { headers: { 'Idempotency-Key': crypto.randomUUID() } },
      ),
    onSuccess: ({ version }, status) => {
      tell(t('triage.saved', { decision: nameOf(status) }));
      setSeen(version);
      setChosen(null);
      setReason('');
      setUntil('');
      setChecked(false);
    },
    onError: () => tell(null),
    // After a conflict the new state is shown too, next to what was written.
    onSettled: () => client.invalidateQueries(),
  });

  const conflict = save.error instanceof ApiError && (save.error.status === 409 || save.error.status === 412);

  return (
    <Section title={t('triage.title')}>
      <Typography color="textSecondary">{t('triage.help')}</Typography>
      {result}
      <Stack
        component="form"
        noValidate
        spacing={4}
        sx={{ maxWidth: 560 }}
        onSubmit={(event) => {
          event.preventDefault();
          setChecked(true);
          const over = hasEnd(decision) && until !== '' && Date.parse(endOfDay(until)) <= Date.now();
          setRefusedDay(over ? until : '');
          if (!decision || !reason.trim() || over) {
            event.currentTarget.querySelector<HTMLElement>(!decision ? 'input[type=radio]' : !reason.trim() ? 'textarea' : 'input[type=date]')?.focus();
          } else if (!save.isPending) {
            save.mutate(decision);
          }
        }}
      >
        {overtaken ? (
          <Alert severity="warning">
            {t('triage.overtaken', { actor: last?.actor, status: t(`status.finding.${finding.status}`) })}
            {last?.reason ? ` ${t('triage.overtakenReason', { reason: last.reason })}` : null} {t('triage.overtakenNext')}
          </Alert>
        ) : null}
        {save.error && !(conflict && overtaken) ? <ErrorMessage error={save.error} /> : null}
        <FormControl error={checked && !decision} disabled={save.isPending}>
          <FormLabel id="decision">{t('triage.status')}</FormLabel>
          <RadioGroup aria-labelledby="decision" aria-describedby={checked && !decision ? 'decision-error' : undefined} value={decision} onChange={(event) => setChosen(event.target.value as Decision)}>
            {offered.map((item) => (
              <FormControlLabel key={item} value={item} control={<Radio />} label={nameOf(item)} />
            ))}
          </RadioGroup>
          {checked && !decision ? <FormHelperText id="decision-error">{t('triage.choose')}</FormHelperText> : null}
        </FormControl>
        <TextField
          label={t('triage.reason')}
          helperText={checked && !reason.trim() ? t('triage.reasonRequired') : t('triage.reasonHelp')}
          error={checked && !reason.trim()}
          value={reason}
          onChange={(event) => setReason(event.target.value)}
          disabled={save.isPending}
          slotProps={{ htmlInput: { maxLength: 1000 } }}
          required
          multiline
          minRows={2}
        />
        {hasEnd(decision) ? (
          <TextField
            type="date"
            label={t('triage.until')}
            error={past}
            helperText={t(past ? 'triage.untilPast' : 'triage.untilHelp')}
            value={until}
            onChange={(event) => setUntil(event.target.value)}
            disabled={save.isPending}
            slotProps={{ inputLabel: { shrink: true } }}
          />
        ) : null}
        <Button type="submit" variant="contained" loading={save.isPending} loadingPosition="start" sx={{ alignSelf: 'start' }}>
          {save.isPending ? t('triage.busy') : t('triage.submit')}
        </Button>
      </Stack>
    </Section>
  );
}
