import Container from '@mui/material/Container';

import { NotFound } from '@/components/shell/NotFound';
import { titled } from '@/i18n/server';

export const generateMetadata = titled('notFound.title');

/** Outside the workspaces nobody has to be signed in, so there is no menu here. */
export default function NotFoundPage() {
  return (
    <Container component="main" sx={{ py: 12 }}>
      <NotFound />
    </Container>
  );
}
