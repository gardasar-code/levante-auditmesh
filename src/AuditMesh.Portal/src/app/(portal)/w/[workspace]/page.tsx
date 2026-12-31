import { redirect } from 'next/navigation';

export default async function WorkspacePage({ params }: Readonly<{ params: Promise<{ workspace: string }> }>) {
  redirect(`/w/${(await params).workspace}/runs`);
}
