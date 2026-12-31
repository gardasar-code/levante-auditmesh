'use client';

import type { ReactNode } from 'react';
import Alert from '@mui/material/Alert';
import AlertTitle from '@mui/material/AlertTitle';
import { useTranslation } from 'react-i18next';

import { ApiError } from '@/lib/request';

const known: Record<number, 'offline' | 'forbidden' | 'notFound' | 'conflict'> = { 0: 'offline', 403: 'forbidden', 404: 'notFound', 409: 'conflict', 412: 'conflict' };

export function ErrorMessage({ error, action }: Readonly<{ error: unknown; action?: ReactNode }>) {
  const { t } = useTranslation();
  const status = error instanceof ApiError ? error.status : 0;
  const key = known[status];
  return (
    <Alert severity="error" action={action}>
      <AlertTitle>{t('error.title')}</AlertTitle>
      {key ? t(`error.${key}`) : t('error.other', { status })}
      {/* For a wrong request the API says what is wrong with it. */}
      {status === 400 && error instanceof ApiError && error.message ? ` ${error.message}` : null}
    </Alert>
  );
}
