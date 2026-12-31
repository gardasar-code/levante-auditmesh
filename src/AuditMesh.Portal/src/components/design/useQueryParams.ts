'use client';

import { usePathname, useRouter, useSearchParams } from 'next/navigation';

/** Filters, tabs and pages live in the address, so a colleague can open the same view. */
export function useQueryParams() {
  const router = useRouter();
  const path = usePathname();
  const params = useSearchParams();
  const change = (changes: Record<string, string | null>) => {
    const next = new URLSearchParams(params);
    for (const [name, value] of Object.entries(changes)) {
      if (value) {
        next.set(name, value);
      } else {
        next.delete(name);
      }
    }

    const query = next.toString();
    router.replace(query ? `${path}?${query}` : path, { scroll: false });
  };
  return { params, change };
}
