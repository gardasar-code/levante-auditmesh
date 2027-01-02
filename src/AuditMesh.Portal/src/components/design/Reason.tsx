'use client';

import { useTranslation } from 'react-i18next';

import { translateReason } from '@/lib/reasons';

import { AgentText } from './AgentText';

/** A reason of the API. One that the portal cannot translate stays in English and is marked as such for a screen reader. */
export function Reason({ text, byPerson = false, byAgent = false }: Readonly<{ text: string | null | undefined; /** It can be written by a person, in any language. */ byPerson?: boolean; /** Or by an agent. */ byAgent?: boolean }>) {
  const { i18n } = useTranslation();
  if (!text) {
    return null;
  }

  const translated = i18n.language === 'ru' ? translateReason(text) : null;
  if (byAgent && !translated) {
    return <AgentText>{text}</AgentText>;
  }

  return translated ? <span>{translated}</span> : <span lang={byPerson ? undefined : 'en'}>{text}</span>;
}
