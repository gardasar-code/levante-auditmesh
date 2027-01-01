'use client';

import NextLink from 'next/link';
import Link from '@mui/material/Link';
import { useTranslation } from 'react-i18next';

import { findingOf, partName } from '@/lib/parts';

export function PartName({ workspace, part }: Readonly<{ workspace: string; part: string }>) {
  const { t } = useTranslation();
  const finding = findingOf(part);
  return finding ? (
    <Link component={NextLink} href={`/w/${workspace}/findings/${finding}`}>
      {partName(part, t)}
    </Link>
  ) : (
    partName(part, t)
  );
}
