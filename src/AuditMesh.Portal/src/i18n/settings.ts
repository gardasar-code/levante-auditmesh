import { createInstance, type i18n } from 'i18next';
import { initReactI18next } from 'react-i18next';

import { en } from './en';
import { ru } from './ru';

export const locales = ['en', 'ru'] as const;
export type Locale = (typeof locales)[number];
export const localeCookie = 'auditmesh-locale';

export function parseLocale(value: string | undefined): Locale | null {
  return locales.find((locale) => locale === value) ?? null;
}

/** The first known language of the header, English otherwise. */
export function preferredLocale(header: string | null): Locale {
  for (const part of (header ?? '').split(',')) {
    const locale = parseLocale(part.trim().slice(0, 2).toLowerCase());
    if (locale) {
      return locale;
    }
  }

  return 'en';
}

/** Texts of findings are data: they are shown as they are and never go through here. */
export function createI18n(locale: Locale): i18n {
  const instance = createInstance();
  void instance.use(initReactI18next).init({
    lng: locale,
    fallbackLng: 'en',
    resources: { en: { translation: en }, ru: { translation: ru } },
    // React escapes everything itself.
    interpolation: { escapeValue: false },
    initAsync: false,
  });
  return instance;
}
