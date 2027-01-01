import type { ReactNode } from 'react';
import Box from '@mui/material/Box';

/** What only some readers need. The browser brings the keyboard and the state. */
export function Disclosure({ title, children }: Readonly<{ title: string; children: ReactNode }>) {
  return (
    <Box component="details">
      <Box component="summary" sx={{ cursor: 'pointer', color: 'text.secondary', minHeight: 24, width: 'fit-content', '@media (pointer: coarse)': { minHeight: 44 } }}>
        {title}
      </Box>
      <Box sx={{ pt: 2 }}>{children}</Box>
    </Box>
  );
}
