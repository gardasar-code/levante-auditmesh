import { WorkspacesScreen } from '@/components/shell/WorkspacesScreen';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('workspaces.title');

export default function HomePage() {
  return <WorkspacesScreen />;
}
