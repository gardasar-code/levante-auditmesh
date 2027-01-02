import 'server-only';

import type { Metadata } from 'next';
import { cookies, headers } from 'next/headers';

import { createI18n, localeCookie, parseLocale, preferredLocale, type Locale } from './settings';

type PageTitle = 'app.overview' | 'app.trends' | 'app.repositories' | 'app.runs' | 'app.findings' | 'app.publications' | 'app.approvals' | 'app.schedules' | 'app.system' | 'workspaces.title' | 'signIn.title' | 'notFound.title' | 'run.title' | 'findings.finding' | 'publications.planTitle';

/** The name of a page for the tab and the history of the browser. */
export const titled = (key: PageTitle) => async (): Promise<Metadata> => ({ title: createI18n(await readLocale()).t(key) });

export async function readLocale(): Promise<Locale> {
  return parseLocale((await cookies()).get(localeCookie)?.value) ?? preferredLocale((await headers()).get('accept-language'));
}
