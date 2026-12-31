import { SystemScreen } from '@/components/system/SystemScreen';

export default async function SystemPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <SystemScreen workspace={(await params).workspace} />;
}
