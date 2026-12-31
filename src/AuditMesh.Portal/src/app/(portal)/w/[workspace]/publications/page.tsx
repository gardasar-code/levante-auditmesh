import { PublicationsScreen } from '@/components/publications/PublicationsScreen';

export default async function PublicationsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  const { workspace } = await params;
  return <PublicationsScreen workspace={workspace} />;
}
