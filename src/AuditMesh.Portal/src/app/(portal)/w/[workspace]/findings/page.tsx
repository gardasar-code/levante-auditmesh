import { FindingsScreen } from '@/components/findings/FindingsScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.findings');

export default async function FindingsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <FindingsScreen workspace={(await params).workspace} />;
}
