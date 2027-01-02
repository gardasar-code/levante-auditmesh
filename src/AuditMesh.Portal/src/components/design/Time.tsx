'use client';

import { useTranslation } from 'react-i18next';

export function formatTime(value: string, locale: string, seconds = false): string {
  return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: seconds ? 'medium' : 'short' }).format(new Date(value));
}

export function formatClock(value: number, locale: string): string {
  return new Intl.DateTimeFormat(locale, { timeStyle: 'medium' }).format(value);
}

/** "1:02:03". Null while there is no beginning. */
export function duration(from: string | null, to: string | null, now: number): string | null {
  if (!from) {
    return null;
  }

  const seconds = Math.max(0, Math.floor(((to ? Date.parse(to) : now) - Date.parse(from)) / 1000));
  const two = (value: number) => String(value).padStart(2, '0');
  return `${Math.floor(seconds / 3600)}:${two(Math.floor(seconds / 60) % 60)}:${two(seconds % 60)}`;
}

export function Time({ value, seconds }: Readonly<{ value: string; seconds?: boolean }>) {
  const { i18n } = useTranslation();
  return <time dateTime={value} style={{ whiteSpace: 'nowrap' }}>{formatTime(value, i18n.language, seconds)}</time>;
}
