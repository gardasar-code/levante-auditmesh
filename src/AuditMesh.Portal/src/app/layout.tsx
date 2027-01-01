import type { Metadata, Viewport } from 'next';
import type { ReactNode } from 'react';
import { headers } from 'next/headers';
import { AppRouterCacheProvider } from '@mui/material-nextjs/v16-appRouter';
import InitColorSchemeScript from '@mui/material/InitColorSchemeScript';

import { readLocale } from '@/i18n/server';

import { Providers } from './providers';

export const metadata: Metadata = { title: { default: 'Levante.AuditMesh', template: '%s · Levante.AuditMesh' }, robots: { index: false, follow: false } };

export const viewport: Viewport = { width: 'device-width', initialScale: 1, viewportFit: 'cover' };

export default async function RootLayout({ children }: Readonly<{ children: ReactNode }>) {
  const nonce = (await headers()).get('x-nonce') ?? undefined;
  const locale = await readLocale();

  return (
    <html lang={locale} suppressHydrationWarning>
      <body>
        {/* Before the content: otherwise the dark theme starts with a white flash. */}
        <InitColorSchemeScript attribute="class" defaultMode="system" nonce={nonce} />
        <AppRouterCacheProvider options={{ nonce, enableCssLayer: true }}>
          <Providers locale={locale}>{children}</Providers>
        </AppRouterCacheProvider>
      </body>
    </html>
  );
}
