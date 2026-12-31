import { SchedulesScreen } from '@/components/schedules/SchedulesScreen';

export default async function SchedulesPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <SchedulesScreen workspace={(await params).workspace} />;
}
