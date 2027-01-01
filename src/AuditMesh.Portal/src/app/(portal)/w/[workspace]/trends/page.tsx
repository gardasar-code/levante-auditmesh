import { TrendsScreen } from '@/components/overview/TrendsScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.trends');

export default async function TrendsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <TrendsScreen workspace={(await params).workspace} />;
}
