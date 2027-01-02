'use client';

import type { ReactNode } from 'react';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import type { Role } from '@/lib/generated/model';

/** Stands where others have a button, so nobody looks for it. */
export function NeedsRole({ role, children }: Readonly<{ role: Role; children: ReactNode }>) {
  const { t } = useTranslation();
  return (
    <Typography color="textSecondary" sx={{ maxWidth: '65ch' }}>
      {children} {t('role.needed', { role: t(`role.${role}`) })}
    </Typography>
  );
}
