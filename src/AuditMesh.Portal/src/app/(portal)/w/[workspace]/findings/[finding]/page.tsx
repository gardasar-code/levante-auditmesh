import { FindingScreen } from '@/components/findings/FindingScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('findings.finding');

export default async function FindingPage({ params }: Readonly<{ params: Promise<{ workspace: string; finding: string }> }>) {
  const { workspace, finding } = await params;
  return <FindingScreen workspace={workspace} finding={finding} />;
}
