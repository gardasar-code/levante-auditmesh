'use client';

import type { ComponentProps } from 'react';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from './DataTable';
import { useQueryParams } from './useQueryParams';

export const pageSize = 50;

/** For a list that is already in the browser and can have thousands of rows. The page lives in the address, under its own name. */
export function PagedTable<T>({ name, ...table }: Readonly<ComponentProps<typeof DataTable<T>> & { name: string }>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const total = table.rows.length;
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const asked = Number.parseInt(params.get(name) ?? '1', 10);
  const page = Math.min(pages, Math.max(1, Number.isNaN(asked) ? 1 : asked));
  const from = (page - 1) * pageSize;
  // The button stays focusable at the end of the list, so the keyboard does not lose its place.
  const move = (to: number) => ({ 'aria-disabled': to < 1 || to > pages, onClick: () => (to < 1 || to > pages ? undefined : change({ [name]: to === 1 ? null : String(to) })) });

  return (
    <Stack spacing={2}>
      <DataTable {...table} rows={table.rows.slice(from, from + pageSize)} />
      {pages > 1 ? (
        <Stack component="nav" direction="row" aria-label={t('pages.of', { table: table.label })} sx={{ alignItems: 'center', gap: 2, flexWrap: 'wrap' }}>
          <Button {...move(page - 1)}>{t('pages.previous')}</Button>
          <Typography role="status">{t('pages.shown', { from: from + 1, to: Math.min(total, from + pageSize), total })}</Typography>
          <Button {...move(page + 1)}>{t('common.next')}</Button>
        </Stack>
      ) : null}
    </Stack>
  );
}
