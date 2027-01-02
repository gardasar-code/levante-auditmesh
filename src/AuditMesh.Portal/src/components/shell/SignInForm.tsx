'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useMutation } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { leaveTo } from '@/lib/leave';

import { LanguageSwitch } from './LanguageSwitch';

type Failure = 'refused' | 'unavailable';

async function signIn(token: string): Promise<Failure | null> {
  try {
    const response = await fetch('/api/session', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ token }) });
    return response.ok ? null : response.status === 401 ? 'refused' : 'unavailable';
  } catch {
    return 'unavailable';
  }
}

export function SignInForm({ version, returnTo }: Readonly<{ version: string | null; returnTo: string }>) {
  const { t } = useTranslation();
  const [token, setToken] = useState('');
  const [missing, setMissing] = useState(false);
  const attempt = useMutation({
    mutationFn: signIn,
    onSuccess: (failure) => {
      if (!failure) {
        leaveTo(returnTo);
      }
    },
  });
  const busy = attempt.isPending || (attempt.isSuccess && !attempt.data);

  return (
    <Container component="main" maxWidth="xs" sx={{ py: 12 }}>
      <Stack spacing={6}>
        <Typography variant="h1">{t('app.name')}</Typography>
        <Card>
          <CardContent>
            <Stack
              component="form"
              spacing={4}
              noValidate
              onSubmit={(event) => {
                event.preventDefault();
                setMissing(!token.trim());
                if (token.trim() && !busy) {
                  attempt.mutate(token);
                }
              }}
            >
              <Typography variant="h2">{t('signIn.title')}</Typography>
              {attempt.data ? <Alert severity="error">{t(`signIn.${attempt.data}`)}</Alert> : null}
              <TextField
                label={t('signIn.token')}
                helperText={missing ? t('signIn.required') : t('signIn.help')}
                error={missing}
                type="password"
                autoComplete="current-password"
                value={token}
                onChange={(event) => setToken(event.target.value)}
                required
                fullWidth
              />
              <Button type="submit" variant="contained" loading={busy} loadingPosition="start">
                {busy ? t('signIn.busy') : t('signIn.submit')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
        <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', gap: 4 }}>
          <Typography color="textSecondary" sx={{ minWidth: 0, overflowWrap: 'anywhere' }}>{version ? t('signIn.apiVersion', { version: version.replace(/(\+.{7}).*/, '$1') }) : t('signIn.apiDown')}</Typography>
          <LanguageSwitch />
        </Stack>
      </Stack>
    </Container>
  );
}
