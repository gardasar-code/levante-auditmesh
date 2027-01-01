import { RunsScreen } from '@/components/runs/RunsScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.runs');

export default async function RunsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <RunsScreen workspace={(await params).workspace} />;
}
