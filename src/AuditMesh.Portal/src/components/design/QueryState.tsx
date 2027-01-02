'use client';

import type { ReactNode } from 'react';
import Button from '@mui/material/Button';
import Skeleton from '@mui/material/Skeleton';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from './ErrorMessage';
import { formatClock } from './Time';

interface Props<T> {
  query: Pick<UseQueryResult<T, unknown>, 'data' | 'error' | 'refetch' | 'dataUpdatedAt'>;
  /** What stands above an error when there is no data. Without it the page has no heading then. */
  heading?: ReactNode;
  children: (data: T) => ReactNode;
}

/** Old data stays visible when a later request fails, together with the error: it must not look current. */
export function QueryState<T>({ query, heading, children }: Readonly<Props<T>>) {
  const { t, i18n } = useTranslation();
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
    return error ? (
      <Stack spacing={3}>
        {heading}
        {error}
      </Stack>
    ) : (
      <Stack role="status" aria-label={t('common.loading')} spacing={2}>
        <Skeleton variant="rounded" height={40} />
        <Skeleton variant="rounded" height={120} />
      </Stack>
    );
  }

  return (
    <>
      {error}
      {error ? <Typography color="textSecondary">{t('error.stale', { time: formatClock(query.dataUpdatedAt, i18n.language) })}</Typography> : null}
      {children(query.data)}
    </>
  );
}
