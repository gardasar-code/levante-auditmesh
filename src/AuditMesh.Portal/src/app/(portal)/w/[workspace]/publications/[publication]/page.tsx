import { PublicationScreen } from '@/components/publications/PublicationScreen';

export default async function PublicationPage({ params }: Readonly<{ params: Promise<{ workspace: string; publication: string }> }>) {
  const { workspace, publication } = await params;
  return <PublicationScreen workspace={workspace} publication={publication} />;
}
