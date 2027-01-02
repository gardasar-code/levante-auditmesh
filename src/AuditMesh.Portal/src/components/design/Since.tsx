'use client';

import { useSyncExternalStore } from 'react';
import Chip from '@mui/material/Chip';
import { useTranslation } from 'react-i18next';

import { formatTime } from './Time';
import { useQueryParams } from './useQueryParams';

/** A moment in the address that is a part of the filter. Nothing when it is missing or not a time. */
export function readSince(params: { get: (name: string) => string | null }, name: string): string | undefined {
  const value = params.get(name);
  return value && !Number.isNaN(Date.parse(value)) ? value : undefined;
}

const subscribe = () => () => undefined;

/** Shows the filter that came with a link, and removes it. */
export function Since({ name }: Readonly<{ name: 'since' | 'newSince' | 'changedSince' | 'endsBefore' }>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const value = readSince(params, name);
  // The server does not know the time zone of the reader, so it leaves the moment out.
  const inBrowser = useSyncExternalStore(subscribe, () => true, () => false);
  return value && inBrowser ? <Chip label={t(`filter.${name}`, { time: formatTime(value, i18n.language) })} onDelete={() => change({ [name]: null, cursor: null })} sx={{ alignSelf: 'end' }} /> : null;
}
