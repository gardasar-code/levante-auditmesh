'use client';

import type { ReactNode } from 'react';
import Alert from '@mui/material/Alert';
import AlertTitle from '@mui/material/AlertTitle';
import { useTranslation } from 'react-i18next';

import { ApiError } from '@/lib/request';

import { CopyButton } from './CopyButton';
import { Reason } from './Reason';

const known: Record<number, 'offline' | 'forbidden' | 'notFound' | 'conflict' | 'gone' | 'busy'> = { 0: 'offline', 403: 'forbidden', 404: 'notFound', 409: 'conflict', 410: 'gone', 412: 'conflict', 429: 'busy' };

/** @param refused What a conflict means here, when it is not somebody else's change. The reason of the API follows. */
export function ErrorMessage({ error, action, refused }: Readonly<{ error: unknown; action?: ReactNode; refused?: string }>) {
  const { t } = useTranslation();
  const status = error instanceof ApiError ? error.status : 0;
  const trace = error instanceof ApiError && status >= 500 ? error.traceId : null;
  const own = status === 409 ? refused : undefined;
  const key = known[status];
  return (
    <Alert severity="error" action={action}>
      <AlertTitle>{t('error.title')}</AlertTitle>
      {own ?? (key ? t(`error.${key}`) : t('error.other', { status }))}
      {/* For a wrong request the API says what is wrong with it. */}
      {(status === 400 || own) && error instanceof ApiError && error.message ? <> <Reason text={error.message} /></> : null}
      {trace ? (
        <div>
          {t('error.trace')} <code>{trace}</code> <CopyButton text={trace} name={t('error.trace')} />
        </div>
      ) : null}
    </Alert>
  );
}
