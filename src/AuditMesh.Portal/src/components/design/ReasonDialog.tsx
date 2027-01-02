'use client';

import { useRef, useState } from 'react';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { ErrorMessage } from './ErrorMessage';

type Props = Readonly<{ title: string; text: string; confirm: string; /** Without a reason it goes on too. */ optional?: boolean; help?: string; act: (reason: string, key: string) => Promise<unknown>; /** After the dialog has gone. */ onDone?: () => void; onClose: () => void }>;

/** Asks for a reason before something that ends the work of somebody else. */
export function ReasonDialog({ title, text, confirm, optional = false, help, act, onDone, onClose }: Props) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const field = useRef<HTMLTextAreaElement>(null);
  const [reason, setReason] = useState('');
  // The same text sent twice is one request, another text is another one.
  const [key, setKey] = useState(() => crypto.randomUUID());
  const [checked, setChecked] = useState(false);
  const missing = checked && !optional && !reason.trim();
  const save = useMutation({
    mutationFn: () => act(reason.trim(), key),
    onSuccess: async () => {
      await client.invalidateQueries();
      onClose();
      onDone?.();
    },
  });

  return (
    <Dialog open fullWidth maxWidth="sm" onClose={save.isPending ? undefined : onClose} aria-labelledby="reason-title">
      <DialogTitle id="reason-title">{title}</DialogTitle>
      <DialogContent>
        <Stack
          component="form"
          id="reason-form"
          noValidate
          spacing={4}
          onSubmit={(event) => {
            event.preventDefault();
            setChecked(true);
            if (!optional && !reason.trim()) {
              field.current?.focus();
            } else if (!save.isPending) {
              save.mutate();
            }
          }}
        >
          <Typography>{text}</Typography>
          {save.error ? <ErrorMessage error={save.error} /> : null}
          <TextField
            label={t('triage.reason')}
            helperText={missing ? t('triage.reasonRequired') : (help ?? t('triage.reasonHelp'))}
            error={missing}
            value={reason}
            onChange={(event) => {
              setReason(event.target.value);
              setKey(crypto.randomUUID());
            }}
            disabled={save.isPending}
            inputRef={field}
            slotProps={{ htmlInput: { maxLength: 1000 } }}
            required={!optional}
            multiline
            minRows={2}
          />
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} disabled={save.isPending}>
          {t('common.cancel')}
        </Button>
        <Button type="submit" form="reason-form" color="error" loading={save.isPending}>
          {confirm}
        </Button>
      </DialogActions>
    </Dialog>
  );
}
