import { RunScreen } from '@/components/runs/RunScreen';

export default async function RunPage({ params }: Readonly<{ params: Promise<{ workspace: string; run: string }> }>) {
  const { workspace, run } = await params;
  return <RunScreen workspace={workspace} run={run} />;
}
