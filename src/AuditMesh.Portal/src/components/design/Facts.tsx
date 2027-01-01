import type { ReactNode } from 'react';
import Box from '@mui/material/Box';
import Typography from '@mui/material/Typography';

interface Props {
  items: readonly (readonly [string, ReactNode])[];
  /** Short values next to each other, for the head of a page. */
  inline?: boolean;
}

/** Pairs of a name and a value. */
export function Facts({ items, inline = false }: Readonly<Props>) {
  return (
    <Box
      component="dl"
      sx={inline
        ? { m: 0, display: 'flex', flexWrap: 'wrap', columnGap: 8, rowGap: 2 }
        : { m: 0, display: 'grid', columnGap: 6, rowGap: { xs: 1, sm: 2 }, gridTemplateColumns: { xs: 'minmax(0, 1fr)', sm: 'minmax(min-content, max-content) minmax(0, 1fr)' } }}
    >
      {items.map(([name, value]) => (
        <Box key={name} sx={inline ? undefined : { display: 'contents' }}>
          <Typography component="dt" color="textSecondary" sx={{ maxWidth: '32ch' }}>
            {name}
          </Typography>
          <Typography component="dd" sx={{ m: 0, mb: inline ? 0 : { xs: 2, sm: 0 }, maxWidth: '75ch', overflowWrap: 'anywhere' }}>
            {value}
          </Typography>
        </Box>
      ))}
    </Box>
  );
}
