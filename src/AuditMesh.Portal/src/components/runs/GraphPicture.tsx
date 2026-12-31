'use client';

import Box from '@mui/material/Box';
import { useTranslation } from 'react-i18next';

import { layout, type LinkState } from '@/lib/graph';
import type { LinkView } from '@/lib/generated/model';

const width = 200;
const height = 40;
const gapX = 160;
const gapY = 32;
const margin = 8;
const maxLetters = 24;

const dashes: Record<LinkState, string | undefined> = { current: undefined, consumerOlder: '10 5', weak: '5 5', unknown: '2 5' };

/** For the eyes only: the table next to it says the same to everybody else. */
export function GraphPicture({ links }: Readonly<{ links: readonly LinkView[] }>) {
  const { t } = useTranslation();
  const { nodes, arrows } = layout(links);
  const left = (column: number) => margin + column * (width + gapX);
  const top = (row: number) => margin + row * (height + gapY);
  const place = new Map(nodes.map((node) => [node.id, { x: left(node.column), y: top(node.row) }]));
  const right = left(Math.max(...nodes.map((node) => node.column))) + width + margin;
  const bottom = top(Math.max(...nodes.map((node) => node.row))) + height + margin;

  return (
    <Box sx={{ overflowX: 'auto' }} tabIndex={0} role="region" aria-label={t('graph.picture')}>
      <Box component="svg" role="img" aria-label={t('graph.picture')} viewBox={`0 0 ${right} ${bottom}`} sx={{ width: right, maxWidth: 'none', height: bottom, display: 'block', fontSize: 'body1.fontSize' }}>
        <defs>
          <marker id="arrow" viewBox="0 0 10 10" refX="10" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse">
            <Box component="path" d="M0 0 10 5 0 10z" sx={{ fill: 'text.secondary', color: 'text.secondary' }} fill="currentColor" />
          </marker>
        </defs>
        {arrows.map((arrow) => {
          const from = place.get(arrow.consumer);
          const to = place.get(arrow.provider);
          if (!from || !to) {
            return null;
          }

          const forward = to.x > from.x;
          const start = { x: from.x + (forward ? width : width / 2), y: from.y + (forward ? height / 2 : height) };
          const end = { x: to.x + (forward ? 0 : width / 2), y: to.y + (forward ? height / 2 : height) };
          const middle = (start.x + end.x) / 2;
          const path = forward
            ? `M${start.x} ${start.y} C${middle} ${start.y} ${middle} ${end.y} ${end.x} ${end.y}`
            : `M${start.x} ${start.y} C${start.x} ${start.y + gapY} ${end.x} ${end.y + gapY} ${end.x} ${end.y}`;
          return (
            <Box key={`${arrow.consumer}>${arrow.provider}`} component="g" sx={{ color: arrow.state === 'current' ? 'primary.main' : 'text.secondary' }}>
              <path d={path} fill="none" stroke="currentColor" strokeWidth={2} strokeDasharray={dashes[arrow.state]} markerEnd="url(#arrow)" />
              <Box component="text" x={middle} y={(start.y + end.y) / 2 - 6} textAnchor="middle" fill="currentColor" sx={{ typography: 'caption', paintOrder: 'stroke', stroke: 'var(--mui-palette-background-default)', strokeWidth: 6 }}>
                {t(`link.${arrow.state}`)}
              </Box>
            </Box>
          );
        })}
        {nodes.map((node) => {
          const at = place.get(node.id)!;
          return (
            <Box key={node.id} component="g" sx={{ color: 'text.primary' }}>
              <title>{node.id}</title>
              <Box component="rect" x={at.x} y={at.y} width={width} height={height} rx={8} sx={{ fill: 'var(--mui-palette-background-paper)', stroke: 'var(--mui-palette-text-secondary)' }} />
              <Box component="text" x={at.x + width / 2} y={at.y + height / 2} dominantBaseline="central" textAnchor="middle" fill="currentColor" sx={{ typography: 'body1' }}>
                {node.id.length > maxLetters ? `${node.id.slice(0, maxLetters - 1)}…` : node.id}
              </Box>
            </Box>
          );
        })}
      </Box>
    </Box>
  );
}
