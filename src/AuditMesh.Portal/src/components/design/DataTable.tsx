'use client';

import type { ReactNode } from 'react';
import type { Breakpoint } from '@mui/material/styles';
import Paper from '@mui/material/Paper';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableContainer from '@mui/material/TableContainer';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';

export interface Column<T> {
  title: string;
  numeric?: boolean;
  cell: (item: T) => ReactNode;
}

interface Props<T> {
  label: string;
  columns: readonly Column<T>[];
  rows: readonly T[];
  rowKey: (item: T) => string;
  /** Below this width every row is a card, so nothing of it is out of sight. */
  cardsBelow?: Breakpoint;
}

/** A shadow at the side where the table goes on. The covers move with the content, the shadows stay. */
const edges = {
  background: `
    linear-gradient(to right, var(--mui-palette-background-paper) 30%, transparent) 0 0 / 40px 100% no-repeat local,
    linear-gradient(to left, var(--mui-palette-background-paper) 30%, transparent) 100% 0 / 40px 100% no-repeat local,
    linear-gradient(to right, rgba(0,0,0,.35), transparent) 0 0 / 12px 100% no-repeat scroll,
    linear-gradient(to left, rgba(0,0,0,.35), transparent) 100% 0 / 12px 100% no-repeat scroll,
    var(--mui-palette-background-paper)`,
};

const cards = {
  '&, & tbody, & tr, & td': { display: 'block' },
  // Out of sight, but still read aloud.
  '& thead': { position: 'absolute', width: '1px', height: '1px', overflow: 'hidden', clipPath: 'inset(50%)', whiteSpace: 'nowrap' },
  '& tbody tr': { py: 2, borderBottom: '1px solid var(--mui-palette-divider)' },
  '& tbody tr:last-of-type': { borderBottom: 0 },
  '& td': { display: 'grid', gridTemplateColumns: 'clamp(96px, 30%, 160px) minmax(0, 1fr)', columnGap: 3, textAlign: 'start', borderBottom: 0, py: 1, overflowWrap: 'anywhere' },
  '& td::before': { content: 'attr(data-label)', color: 'text.secondary' },
  '& td > div > *': { minWidth: '0 !important' },
  '& td:has(> div:empty)': { display: 'none' },
} as const;

/** A table that is still too wide scrolls inside its own frame. The frame can be reached with the keyboard. */
export function DataTable<T>({ label, columns, rows, rowKey, cardsBelow = 'sm' }: Readonly<Props<T>>) {
  return (
    <TableContainer component={Paper} variant="outlined" tabIndex={0} role="region" aria-label={label} sx={edges}>
      {/* As blocks the elements lose their own roles. */}
      <Table size="small" role="table" sx={(theme) => ({ [theme.breakpoints.down(cardsBelow)]: theme.unstable_sx(cards) })}>
        <TableHead role="rowgroup">
          <TableRow role="row">
            {columns.map((column) => (
              <TableCell key={column.title} role="columnheader" align={column.numeric ? 'right' : 'left'}>
                {column.title}
              </TableCell>
            ))}
          </TableRow>
        </TableHead>
        <TableBody role="rowgroup">
          {rows.map((row) => (
            <TableRow key={rowKey(row)} role="row">
              {columns.map((column) => (
                <TableCell key={column.title} role="cell" data-label={column.title} align={column.numeric ? 'right' : 'left'} sx={{ verticalAlign: 'top', fontVariantNumeric: 'tabular-nums', overflowWrap: 'break-word' }}>
                  {/* One box: in a card the parts of a cell stay together. */}
                  <div>{column.cell(row)}</div>
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}
