'use client';

import { useTranslation } from 'react-i18next';

export function formatTime(value: string, locale: string): string {
  return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value));
}

export function Time({ value }: Readonly<{ value: string }>) {
  const { i18n } = useTranslation();
  return <time dateTime={value}>{formatTime(value, i18n.language)}</time>;
}
