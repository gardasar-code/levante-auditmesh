import { SchedulesScreen } from '@/components/schedules/SchedulesScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.schedules');

export default async function SchedulesPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <SchedulesScreen workspace={(await params).workspace} />;
}
