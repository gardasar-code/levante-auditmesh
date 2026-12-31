'use client';

import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import { useTranslation } from 'react-i18next';

import { useQueryParams } from './useQueryParams';

/** The API gives only the way forward. Going back is the button of the browser or the first page. */
export function Pager({ next }: Readonly<{ next: string | null }>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const later = params.has('cursor');
  return next || later ? (
    <Stack direction="row" spacing={2}>
      {later ? <Button onClick={() => change({ cursor: null })}>{t('common.first')}</Button> : null}
      {next ? <Button onClick={() => change({ cursor: next })}>{t('common.next')}</Button> : null}
    </Stack>
  ) : null;
}
