import { useId } from 'react';
import LinearProgress from '@mui/material/LinearProgress';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';

interface Props {
  label: string;
  /** The same in words. */
  value: string;
  done: number;
  total: number;
  /** Something is missing or failed. */
  warning?: boolean;
}

export function Meter({ label, value, done, total, warning = false }: Readonly<Props>) {
  const id = useId();
  return (
    <div>
      <Stack direction="row" sx={{ justifyContent: 'space-between', gap: 2 }}>
        <span id={id}>{label}</span>
        <Typography component="span" color="textSecondary">
          {value}
        </Typography>
      </Stack>
      <LinearProgress variant="determinate" value={total === 0 ? 0 : (100 * done) / total} aria-labelledby={id} aria-valuetext={value} color={warning ? 'warning' : 'primary'} />
    </div>
  );
}
