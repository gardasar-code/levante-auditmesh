'use client';

import { useState, type ReactNode } from 'react';
import { ThemeProvider } from '@mui/material/styles';
import CssBaseline from '@mui/material/CssBaseline';
import { QueryCache, QueryClient, QueryClientProvider, MutationCache } from '@tanstack/react-query';
import { I18nextProvider } from 'react-i18next';

import { createI18n, type Locale } from '@/i18n/settings';
import { leaveTo } from '@/lib/leave';
import { ApiError } from '@/lib/request';
import { theme } from '@/theme/theme';

function signInAgain(error: Error) {
  if (error instanceof ApiError && error.status === 401) {
    const here = window.location.pathname + window.location.search;
    leaveTo(`/sign-in?returnTo=${encodeURIComponent(here)}`);
  }
}

function createClient() {
  return new QueryClient({
    queryCache: new QueryCache({ onError: signInAgain }),
    mutationCache: new MutationCache({ onError: signInAgain }),
    defaultOptions: {
      queries: {
        staleTime: 1_000,
        // An answer of the API is not repeated, only a missing one.
        retry: (count, error) => count < 2 && error instanceof ApiError && (error.status === 0 || error.status >= 500),
      },
    },
  });
}

export function Providers({ locale, children }: Readonly<{ locale: Locale; children: ReactNode }>) {
  const [client] = useState(createClient);
  const [i18n] = useState(() => createI18n(locale));
  if (i18n.language !== locale) {
    void i18n.changeLanguage(locale);
  }

  return (
    <I18nextProvider i18n={i18n}>
      <QueryClientProvider client={client}>
        <ThemeProvider theme={theme} defaultMode="system">
          <CssBaseline />
          {children}
        </ThemeProvider>
      </QueryClientProvider>
    </I18nextProvider>
  );
}
