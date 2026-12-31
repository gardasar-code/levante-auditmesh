import 'server-only';

import { cookies, headers } from 'next/headers';

import { localeCookie, parseLocale, preferredLocale, type Locale } from './settings';

export async function readLocale(): Promise<Locale> {
  return parseLocale((await cookies()).get(localeCookie)?.value) ?? preferredLocale((await headers()).get('accept-language'));
}
