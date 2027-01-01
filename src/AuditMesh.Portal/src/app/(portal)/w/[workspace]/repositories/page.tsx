import { RepositoriesScreen } from '@/components/overview/RepositoriesScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.repositories');

export default async function RepositoriesPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <RepositoriesScreen workspace={(await params).workspace} />;
}
