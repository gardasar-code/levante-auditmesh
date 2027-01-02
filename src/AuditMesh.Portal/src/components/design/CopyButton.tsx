'use client';

import { useState } from 'react';
import Button from '@mui/material/Button';
import { useTranslation } from 'react-i18next';

/** @param name What is copied, for those who do not see what stands next to the button. */
export function CopyButton({ text, name }: Readonly<{ text: string; name: string }>) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  return (
    <Button size="small" color="inherit" aria-label={`${t(copied ? 'common.copied' : 'common.copy')}: ${name}`} onClick={() => void navigator.clipboard.writeText(text).then(() => setCopied(true))}>
      {t(copied ? 'common.copied' : 'common.copy')}
    </Button>
  );
}
