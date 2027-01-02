'use client';

import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { Disclosure } from '@/components/design/Disclosure';
import { QueryState } from '@/components/design/QueryState';
import { Time } from '@/components/design/Time';
import { useGetExchange } from '@/lib/generated/api';

/** JSON of one line cannot be read by a person. Anything else stays as it came. */
function readable(text: string) {
  try {
    return JSON.stringify(JSON.parse(text), null, 2);
  } catch {
    return text;
  }
}

/** The question and the answer of one call. The texts are data: nothing in them is shown as a link or as markup. */
export function ExchangeDialog({ workspace, run, call, onClose }: Readonly<{ workspace: string; run: string; call: string; onClose: () => void }>) {
  const { t } = useTranslation();
  const exchange = useGetExchange(workspace, run, call);
  const block = (label: string, text: string) => (
    <Box component="pre" role="region" aria-label={label} lang="en" sx={{ m: 0, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', typography: 'body2', fontFamily: 'monospace' }}>
      {readable(text)}
    </Box>
  );

  return (
    <Dialog open fullWidth maxWidth="md" onClose={onClose} aria-labelledby="exchange-title">
      <DialogTitle id="exchange-title">{t('exchange.title')}</DialogTitle>
      <DialogContent tabIndex={0}>
        <QueryState query={exchange}>
          {({ instructions, evidence, answer, expiresAt }) => (
            <Stack spacing={4}>
              <Typography color="textSecondary">
                {t('exchange.help')} <Time value={expiresAt} />
              </Typography>
              <Stack spacing={2}>
                <Typography variant="h3">{t('exchange.answer')}</Typography>
                {answer === null ? <Typography>{t('exchange.none')}</Typography> : block(t('exchange.answer'), answer)}
              </Stack>
              <Disclosure title={t('exchange.evidence')}>{block(t('exchange.evidence'), evidence)}</Disclosure>
              <Disclosure title={t('exchange.instructions')}>{block(t('exchange.instructions'), instructions)}</Disclosure>
            </Stack>
          )}
        </QueryState>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{t('exchange.close')}</Button>
      </DialogActions>
    </Dialog>
  );
}
