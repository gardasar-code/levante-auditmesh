import { ApprovalsScreen } from '@/components/approvals/ApprovalsScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('app.approvals');

export default async function ApprovalsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <ApprovalsScreen workspace={(await params).workspace} />;
}
