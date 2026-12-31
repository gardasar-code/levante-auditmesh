'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';
import Button from '@mui/material/Button';
import Typography from '@mui/material/Typography';
import { useMutation } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from '@/components/design/ErrorMessage';
import { Section } from '@/components/design/Section';
import { recheckFinding } from '@/lib/generated/api';
import type { FindingView } from '@/lib/generated/model';

/** A finding a person decided about is not checked again until it is reopened. */
export const canBeRechecked = ({ status }: FindingView) => status === 'open' || status === 'regressed' || status === 'resolved';

export function RecheckSection({ workspace, finding }: Readonly<{ workspace: string; finding: FindingView }>) {
  const { t } = useTranslation();
  const router = useRouter();
  // One key for the whole visit: a second press after a lost answer does not start a second audit.
  const [key] = useState(() => crypto.randomUUID());
  const recheck = useMutation({
    mutationFn: () => recheckFinding(workspace, finding.id, { headers: { 'Idempotency-Key': key } }),
    onSuccess: (run) => router.push(`/w/${workspace}/runs/${run.id}`),
  });
  const busy = recheck.isPending || recheck.isSuccess;

  return (
    <Section title={t('recheck.title')}>
      <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
        {t('recheck.help', { repositories: finding.repositories.join(', ') })}
      </Typography>
      {recheck.error ? <ErrorMessage error={recheck.error} /> : null}
      <Button variant="outlined" loading={busy} loadingPosition="start" onClick={() => recheck.mutate()} sx={{ alignSelf: 'start' }}>
        {busy ? t('recheck.busy') : t('recheck.submit')}
      </Button>
    </Section>
  );
}
