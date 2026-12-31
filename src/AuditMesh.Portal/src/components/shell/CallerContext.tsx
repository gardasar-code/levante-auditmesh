'use client';

import { createContext, useContext } from 'react';

import type { Caller } from '@/lib/generated/model';

export const CallerContext = createContext<Caller | null>(null);

export function useCaller(): Caller {
  const caller = useContext(CallerContext);
  if (!caller) {
    throw new Error('The screen is outside of the shell.');
  }

  return caller;
}
