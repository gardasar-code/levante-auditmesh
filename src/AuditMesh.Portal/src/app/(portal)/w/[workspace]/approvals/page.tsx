import { ApprovalsScreen } from '@/components/approvals/ApprovalsScreen';

export default async function ApprovalsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <ApprovalsScreen workspace={(await params).workspace} />;
}
