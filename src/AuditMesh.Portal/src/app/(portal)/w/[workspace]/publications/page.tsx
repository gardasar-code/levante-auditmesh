import { PublicationsScreen } from '@/components/publications/PublicationsScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.publications');

export default async function PublicationsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  const { workspace } = await params;
  return <PublicationsScreen workspace={workspace} />;
}
