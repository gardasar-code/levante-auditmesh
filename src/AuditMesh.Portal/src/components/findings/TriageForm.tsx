'use client';

import { useState } from 'react';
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
import { triageFinding } from '@/lib/generated/api';
import type { FindingView } from '@/lib/generated/model';

const decisions = ['acceptedRisk', 'falsePositive', 'suppressed', 'open'] as const;
type Decision = (typeof decisions)[number];

const hasEnd = (decision: Decision | null) => decision === 'acceptedRisk' || decision === 'suppressed';

/** The end of the chosen day where the person is. */
const endOfDay = (day: string) => new Date(`${day}T23:59:59`).toISOString();

export function TriageForm({ workspace, finding }: Readonly<{ workspace: string; finding: FindingView }>) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const [decision, setDecision] = useState<Decision | null>(null);
  const [reason, setReason] = useState('');
  const [until, setUntil] = useState('');
  const [checked, setChecked] = useState(false);
  const save = useMutation({
    mutationFn: (status: Decision) =>
      triageFinding(
        workspace,
        finding.id,
        { status, reason: reason.trim(), expectedVersion: finding.version, expiresAt: hasEnd(status) && until ? endOfDay(until) : null },
        { headers: { 'Idempotency-Key': crypto.randomUUID() } },
      ),
    // After a conflict the new state is shown too. The form starts again with it.
    onSettled: () => client.invalidateQueries(),
  });

  return (
    <Section title={t('triage.title')}>
      <Typography color="textSecondary">{t('triage.help')}</Typography>
      <Stack
        component="form"
        noValidate
        spacing={4}
        sx={{ maxWidth: 560 }}
        onSubmit={(event) => {
          event.preventDefault();
          setChecked(true);
          if (!decision || !reason.trim()) {
            event.currentTarget.querySelector<HTMLElement>(decision ? 'textarea' : 'input[type=radio]')?.focus();
          } else if (!save.isPending) {
            save.mutate(decision);
          }
        }}
      >
        {save.error ? <ErrorMessage error={save.error} /> : null}
        <FormControl error={checked && !decision} disabled={save.isPending}>
          <FormLabel id="decision">{t('triage.status')}</FormLabel>
          <RadioGroup aria-labelledby="decision" aria-describedby={checked && !decision ? 'decision-error' : undefined} value={decision} onChange={(event) => setDecision(event.target.value as Decision)}>
            {decisions.filter((item) => item !== finding.status).map((item) => (
              <FormControlLabel key={item} value={item} control={<Radio />} label={t(`triage.options.${item}`)} />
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
            helperText={t('triage.untilHelp')}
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
