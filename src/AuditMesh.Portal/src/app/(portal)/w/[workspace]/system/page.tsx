import { SystemScreen } from '@/components/system/SystemScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.system');

export default async function SystemPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <SystemScreen workspace={(await params).workspace} />;
}
