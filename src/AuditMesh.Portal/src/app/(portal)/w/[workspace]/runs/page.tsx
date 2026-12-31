import { RunsScreen } from '@/components/runs/RunsScreen';

export default async function RunsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <RunsScreen workspace={(await params).workspace} />;
}
