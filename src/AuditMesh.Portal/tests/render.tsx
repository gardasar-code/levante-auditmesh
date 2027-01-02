import { useState, type ReactNode } from 'react';
import { ThemeProvider } from '@mui/material/styles';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { vi } from 'vitest';

import { CallerContext } from '@/components/shell/CallerContext';
import { createI18n, type Locale } from '@/i18n/settings';
import type { Role } from '@/lib/generated/model';
import { theme } from '@/theme/theme';

import { caller } from './data';

export const router = { push: vi.fn(), replace: vi.fn(), refresh: vi.fn() };
export const address = { path: '/w/shop/runs', query: '', params: { workspace: 'shop' } as Record<string, string> };

export type Answer = { status?: number; body?: unknown } | (() => { status?: number; body?: unknown } | Promise<never>);

export interface Call {
  path: string;
  method: string;
  body: unknown;
  headers: Headers;
}

/** The API by "METHOD path". An unknown path is a 404 and a command without the type of JSON a 415, like in the real one. */
export function stubApi(answers: Record<string, Answer>): Call[] {
  const calls: Call[] = [];
  vi.stubGlobal('fetch', async (url: string, init: RequestInit = {}) => {
    const path = new URL(url, 'http://portal.test').pathname;
    const method = init.method ?? 'GET';
    const headers = new Headers(init.headers);
    calls.push({ path: url, method, body: init.body ? JSON.parse(String(init.body)) : null, headers });
    if (method !== 'GET' && headers.get('content-type') !== 'application/json') {
      return new Response('{}', { status: 415 });
    }

    const answer = answers[`${method} ${path}`] ?? { status: 404, body: { title: 'Not found' } };
    const { status = 200, body = {} } = typeof answer === 'function' ? await answer() : answer;
    return new Response(status === 204 ? null : JSON.stringify(body), { status });
  });
  return calls;
}

export function Wrapper({ children, role = 'admin', locale = 'en' }: { children: ReactNode; role?: Role; locale?: Locale }) {
  const [client] = useState(() => new QueryClient({ defaultOptions: { queries: { retry: false } } }));
  const [i18n] = useState(() => createI18n(locale));
  return (
    <I18nextProvider i18n={i18n}>
      <QueryClientProvider client={client}>
        <ThemeProvider theme={theme}>
          <CallerContext value={caller(role)}>{children}</CallerContext>
        </ThemeProvider>
      </QueryClientProvider>
    </I18nextProvider>
  );
}

export function show(node: ReactNode, { role = 'admin', locale = 'en' }: { role?: Role; locale?: Locale } = {}) {
  const user = userEvent.setup();
  render(<Wrapper role={role} locale={locale}>{node}</Wrapper>);
  return user;
}
