import { notFound } from 'next/navigation';

import { titled } from '@/i18n/server';

export const generateMetadata = titled('notFound.title');

/** An address without a page keeps the menu of its workspace. */
export default function UnknownPage() {
  notFound();
}
