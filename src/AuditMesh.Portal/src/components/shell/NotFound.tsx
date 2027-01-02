'use client';

import NextLink from 'next/link';
import { useParams } from 'next/navigation';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

export function NotFound() {
  const { t } = useTranslation();
  const { workspace } = useParams<{ workspace?: string }>();
  return (
    <Stack spacing={4}>
      <Typography variant="h1">{t('notFound.title')}</Typography>
      <Typography>{t('notFound.text')}</Typography>
      <Link component={NextLink} href={workspace ? `/w/${workspace}` : '/'} sx={{ width: 'fit-content' }}>
        {t(workspace ? 'notFound.overview' : 'notFound.home')}
      </Link>
    </Stack>
  );
}
