import type { ReactNode } from 'react';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';

export function Section({ title, children }: Readonly<{ title: string; children: ReactNode }>) {
  return (
    <Stack component="section" aria-label={title} spacing={3}>
      <Typography variant="h3" component="h2">
        {title}
      </Typography>
      {children}
    </Stack>
  );
}
