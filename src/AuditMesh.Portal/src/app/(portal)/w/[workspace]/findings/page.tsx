import { FindingsScreen } from '@/components/findings/FindingsScreen';

export default async function FindingsPage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  return <FindingsScreen workspace={(await params).workspace} />;
}
