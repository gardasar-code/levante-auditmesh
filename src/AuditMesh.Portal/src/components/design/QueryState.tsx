'use client';

import type { ReactNode } from 'react';
import Button from '@mui/material/Button';
import Skeleton from '@mui/material/Skeleton';
import Stack from '@mui/material/Stack';
import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from './ErrorMessage';

interface Props<T> {
  query: Pick<UseQueryResult<T, unknown>, 'data' | 'error' | 'refetch'>;
  children: (data: T) => ReactNode;
}

/** Old data stays visible when a later request fails, together with the error: it must not look current. */
export function QueryState<T>({ query, children }: Readonly<Props<T>>) {
  const { t } = useTranslation();
  const error = query.error ? (
    <ErrorMessage
      error={query.error}
      action={
        <Button color="inherit" size="small" onClick={() => void query.refetch()}>
          {t('common.retry')}
        </Button>
      }
    />
  ) : null;
  if (query.data === undefined) {
    return (
      error ?? (
        <Stack role="status" aria-label={t('common.loading')} spacing={2}>
          <Skeleton variant="rounded" height={40} />
          <Skeleton variant="rounded" height={120} />
        </Stack>
      )
    );
  }

  return (
    <>
      {error}
      {children(query.data)}
    </>
  );
}
