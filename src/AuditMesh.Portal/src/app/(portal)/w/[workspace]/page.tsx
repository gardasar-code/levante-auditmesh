import { OverviewScreen } from '@/components/overview/OverviewScreen';

export default async function OverviewPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <OverviewScreen workspace={(await params).workspace} />;
}
