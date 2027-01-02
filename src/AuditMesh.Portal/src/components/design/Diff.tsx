import Box from '@mui/material/Box';

import { readDiff } from '@/lib/diff';

const elements = { added: 'ins', removed: 'del', same: 'span', head: 'span' } as const;

/** The sign and the line at the edge say the same as the colour: solid is added, dashed is removed. */
const looks = {
  added: { borderInlineStart: '3px solid var(--mui-palette-success-main)', bgcolor: 'color-mix(in srgb, var(--mui-palette-success-main) 12%, transparent)' },
  removed: { borderInlineStart: '3px dashed var(--mui-palette-error-main)', bgcolor: 'color-mix(in srgb, var(--mui-palette-error-main) 12%, transparent)' },
  same: { borderInlineStart: '3px solid transparent' },
  head: { borderInlineStart: '3px solid transparent', color: 'text.secondary' },
} as const;

export function Diff({ label, text }: Readonly<{ label: string; text: string }>) {
  return (
    <Box component="pre" role="region" lang="en" aria-label={label} sx={{ m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', typography: 'body2', fontFamily: 'monospace' }}>
      {readDiff(text).map((line, index) => (
        <Box key={index} component={elements[line.kind]} sx={{ display: 'block', paddingInlineStart: 2, textDecoration: 'none', ...looks[line.kind] }}>
          {`${line.text}\n`}
        </Box>
      ))}
    </Box>
  );
}
