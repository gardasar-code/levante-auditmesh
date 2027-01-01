import { SignInForm } from '@/components/shell/SignInForm';
import { titled } from '@/i18n/server';
import { readVersion } from '@/lib/caller';
import { safeReturn } from '@/lib/guard';

export const dynamic = 'force-dynamic';

export const generateMetadata = titled('signIn.title');

export default async function SignInPage({ searchParams }: Readonly<{ searchParams: Promise<{ returnTo?: string | string[] }> }>) {
  const { returnTo } = await searchParams;
  return <SignInForm version={await readVersion()} returnTo={safeReturn(typeof returnTo === 'string' ? returnTo : null)} />;
}
