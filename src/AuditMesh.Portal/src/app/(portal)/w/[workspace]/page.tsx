import { OverviewScreen } from '@/components/overview/OverviewScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.overview');

export default async function OverviewPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <OverviewScreen workspace={(await params).workspace} />;
}
