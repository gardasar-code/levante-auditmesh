'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { Reason } from '@/components/design/Reason';
import { ErrorMessage } from '@/components/design/ErrorMessage';
import { preparePublication } from '@/lib/generated/api';

/** A plan calls nobody, so it needs no confirmation. Without a finding it takes everything that has changed. */
export function PlanButton({ workspace, target, finding }: Readonly<{ workspace: string; target: string; finding?: string }>) {
  const { t } = useTranslation();
  const router = useRouter();
  const [nothing, setNothing] = useState<string | null>(null);
  const plan = useMutation({
    mutationFn: () => preparePublication(workspace, { target, findings: finding ? [finding] : [] }, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSuccess: (view) => {
      if (view.issues.length > 0) {
        router.push(`/w/${workspace}/publications/${view.id}`);
      } else {
        setNothing(view.skipped[0]?.reason ?? '');
      }
    },
  });
  const busy = plan.isPending || (plan.isSuccess && nothing === null);

  return (
    <Stack spacing={2} sx={{ alignItems: 'start' }}>
      <Button size="small" variant="outlined" loading={busy} disabled={busy} aria-label={t('publications.prepareOf', { target })} onClick={() => plan.mutate()}>
        {t('publications.prepare')}
      </Button>
      {plan.error ? <ErrorMessage error={plan.error} /> : null}
      <Typography role="status" color="textSecondary">
        {nothing === null ? '' : t('publications.nothing')} {nothing ? <Reason text={nothing} /> : null}
      </Typography>
    </Stack>
  );
}
