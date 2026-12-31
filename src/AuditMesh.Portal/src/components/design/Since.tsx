'use client';

import Chip from '@mui/material/Chip';
import { useTranslation } from 'react-i18next';

import { formatTime } from './Time';
import { useQueryParams } from './useQueryParams';

/** A moment in the address that is a part of the filter. Nothing when it is missing or not a time. */
export function readSince(params: { get: (name: string) => string | null }, name: string): string | undefined {
  const value = params.get(name);
  return value && !Number.isNaN(Date.parse(value)) ? value : undefined;
}

/** Shows the filter that came with a link, and removes it. */
export function Since({ name }: Readonly<{ name: 'since' | 'newSince' | 'changedSince' }>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const value = readSince(params, name);
  return value ? <Chip label={t(`filter.${name}`, { time: formatTime(value, i18n.language) })} onDelete={() => change({ [name]: null, cursor: null })} sx={{ alignSelf: 'end' }} /> : null;
}
