import type { ReactNode } from 'react';

import { Shell } from '@/components/shell/Shell';
import { readCaller } from '@/lib/caller';

export const dynamic = 'force-dynamic';

export default async function PortalLayout({ children }: Readonly<{ children: ReactNode }>) {
  return <Shell caller={await readCaller()}>{children}</Shell>;
}
