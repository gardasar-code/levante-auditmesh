import { TrendsScreen } from '@/components/overview/TrendsScreen';

export default async function TrendsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <TrendsScreen workspace={(await params).workspace} />;
}
