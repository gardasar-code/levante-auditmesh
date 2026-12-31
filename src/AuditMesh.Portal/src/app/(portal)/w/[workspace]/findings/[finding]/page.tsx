import { FindingScreen } from '@/components/findings/FindingScreen';

export default async function FindingPage({ params }: Readonly<{ params: Promise<{ workspace: string; finding: string }> }>) {
  const { workspace, finding } = await params;
  return <FindingScreen workspace={workspace} finding={finding} />;
}
