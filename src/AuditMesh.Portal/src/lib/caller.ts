import 'server-only';

import { cookies, headers } from 'next/headers';
import { redirect } from 'next/navigation';

import { callApi } from './api';
import type { Caller, ProductInfo } from './generated/model';
import { addressHeader, safeReturn } from './guard';
import { open, sessionCookie } from './session';

/** A link that a colleague sent still leads to its page after the sign-in. */
async function signIn(): Promise<never> {
  redirect(`/sign-in?returnTo=${encodeURIComponent(safeReturn((await headers()).get(addressHeader)))}`);
}

/** Who is signed in. The API is asked every time: a token can be taken back. */
export async function readCaller(): Promise<Caller> {
  const token = open((await cookies()).get(sessionCookie)?.value);
  if (!token) {
    return signIn();
  }

  const response = await callApi('/api/v1/me', { token });
  if (response.status === 401) {
    return signIn();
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
