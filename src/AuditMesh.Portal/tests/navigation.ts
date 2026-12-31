import { vi } from 'vitest';

import { address, router } from './render';

vi.mock('next/navigation', () => ({
  useRouter: () => router,
  usePathname: () => address.path,
  useSearchParams: () => new URLSearchParams(address.query),
  useParams: () => address.params,
}));
