import 'server-only';

import { cookies } from 'next/headers';
import { redirect } from 'next/navigation';

import { callApi } from './api';
import type { Caller, ProductInfo } from './generated/model';
import { open, sessionCookie } from './session';

/** Who is signed in. The API is asked every time: a token can be taken back. */
export async function readCaller(): Promise<Caller> {
  const token = open((await cookies()).get(sessionCookie)?.value);
  if (!token) {
    redirect('/sign-in');
  }

  const response = await callApi('/api/v1/me', { token });
  if (response.status === 401) {
    redirect('/sign-in');
  }

  if (!response.ok) {
    throw new Error(`The API answered with ${response.status}.`);
  }

  return (await response.json()) as Caller;
}

export async function readVersion(): Promise<string | null> {
  try {
    const response = await callApi('/api/v1/system');
    return response.ok ? ((await response.json()) as ProductInfo).version : null;
  } catch {
    return null;
  }
}
