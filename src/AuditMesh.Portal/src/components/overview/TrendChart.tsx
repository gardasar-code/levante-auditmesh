'use client';

import Box from '@mui/material/Box';
import Tooltip from '@mui/material/Tooltip';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { formatTime } from '@/components/design/Time';
import type { TrendPoint } from '@/lib/generated/model';

const height = 180;

/** Before the first complete audit there is no number, and that is not a zero. */
export const isKnown = (point: TrendPoint) => point.fresh + point.stale > 0;

/** The next round number that is divisible by two, so the middle line has a whole number too. */
export function topOf(values: readonly number[]): number {
  const max = Math.max(2, ...values);
  const size = 10 ** Math.floor(Math.log10(max));
  return [1, 2, 4, 6, 8, 10].map((step) => step * size).find((step) => step >= max && step % 2 === 0) ?? 10 * size;
}

/** For the eyes only: the table under it has the same numbers. A dashed line means that some repositories had never been checked. */
export function TrendChart({ points }: Readonly<{ points: readonly TrendPoint[] }>) {
  const { t, i18n } = useTranslation();
  const top = topOf(points.map((point) => point.open));
  const x = (index: number) => (index / (points.length - 1)) * 100;
  const y = (value: number) => 100 - (value / top) * 100;
  const first = points[0]!;
  const last = points.at(-1)!;
  const day = (value: string) => new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium' }).format(new Date(value));

  return (
    <Box aria-hidden sx={{ maxWidth: 960, overflowX: 'clip' }}>
      <Box sx={{ display: 'grid', gridTemplateColumns: 'auto 1fr', columnGap: 2 }}>
        <Box sx={{ height: height + 16, display: 'flex', flexDirection: 'column', justifyContent: 'space-between', textAlign: 'end', my: -2 }}>
          {[top, top / 2, 0].map((value) => (
            <Typography key={value} variant="caption" color="textSecondary" sx={{ fontVariantNumeric: 'tabular-nums' }}>
              {value}
            </Typography>
          ))}
        </Box>
        <Box sx={{ position: 'relative', height, mx: 2 }}>
          <Box component="svg" viewBox="0 0 100 100" preserveAspectRatio="none" sx={{ position: 'absolute', inset: 0, width: '100%', height: '100%', overflow: 'visible' }}>
            {[0, 50, 100].map((line) => (
              <Box key={line} component="line" x1={0} x2={100} y1={line} y2={line} vectorEffect="non-scaling-stroke" sx={{ stroke: 'var(--mui-palette-divider)' }} />
            ))}
            {points.slice(1).map((point, index) => {
              const before = points[index]!;
              if (!isKnown(before)) {
                return null;
              }

              return (
                <Box
                  key={point.at}
                  component="line"
                  x1={x(index)}
                  y1={y(before.open)}
                  x2={x(index + 1)}
                  y2={y(point.open)}
                  vectorEffect="non-scaling-stroke"
                  strokeWidth={2}
                  strokeLinecap="round"
                  strokeDasharray={before.unknown > 0 || point.unknown > 0 ? '2 6' : undefined}
                  sx={{ stroke: 'var(--mui-palette-primary-main)' }}
                />
              );
            })}
          </Box>
          {points.map((point, index) => (
            <Tooltip
              key={point.at}
              title={
                <>
                  {formatTime(point.at, i18n.language)}
                  <br />
                  {isKnown(point) ? t('trends.openAt', { count: point.open }) : t('trends.unknown')}
                  <br />
                  {t('trends.checkedAt', { fresh: point.fresh, total: point.fresh + point.stale + point.unknown })}
                </>
              }
            >
              <Box sx={{ position: 'absolute', top: 0, bottom: 0, left: `${x(index)}%`, width: `${100 / (points.length - 1)}%`, transform: 'translateX(-50%)', '&:hover > span': { width: 12, height: 12 } }}>
                {isKnown(point) ? (
                  <Box
                    component="span"
                    sx={{ position: 'absolute', left: '50%', top: `${y(point.open)}%`, width: 8, height: 8, borderRadius: '50%', transform: 'translate(-50%, -50%)', bgcolor: 'primary.main', boxShadow: '0 0 0 2px var(--mui-palette-background-default)' }}
                  />
                ) : null}
              </Box>
            </Tooltip>
          ))}
        </Box>
        <span />
        <Box sx={{ display: 'flex', justifyContent: 'space-between', mt: 2 }}>
          <Typography variant="caption" color="textSecondary">{day(first.at)}</Typography>
          <Typography variant="caption" color="textSecondary">{day(last.at)}</Typography>
        </Box>
      </Box>
    </Box>
  );
}
