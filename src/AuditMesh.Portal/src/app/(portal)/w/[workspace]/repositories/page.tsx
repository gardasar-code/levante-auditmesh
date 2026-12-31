import { RepositoriesScreen } from '@/components/overview/RepositoriesScreen';

export default async function RepositoriesPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <RepositoriesScreen workspace={(await params).workspace} />;
}
