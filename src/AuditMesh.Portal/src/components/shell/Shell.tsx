'use client';

import type { ReactNode } from 'react';
import NextLink from 'next/link';
import { useParams, usePathname } from 'next/navigation';
import AppBar from '@mui/material/AppBar';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Toolbar from '@mui/material/Toolbar';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import type { Caller } from '@/lib/generated/model';
import { leaveTo } from '@/lib/leave';

import { CallerContext } from './CallerContext';
import { LanguageSwitch } from './LanguageSwitch';

async function signOut() {
  await fetch('/api/session', { method: 'DELETE', headers: { 'content-type': 'application/json' } }).catch(() => null);
  leaveTo('/sign-in');
}

export function Shell({ caller, children }: Readonly<{ caller: Caller; children: ReactNode }>) {
  const { t } = useTranslation();
  const { workspace } = useParams<{ workspace?: string }>();
  const path = usePathname();

  return (
    <CallerContext value={caller}>
      <Link
        href="#content"
        sx={{ position: 'absolute', insetInlineStart: -9999, zIndex: 'tooltip', bgcolor: 'background.paper', p: 2, '&:focus': { insetInlineStart: 8, top: 8 } }}
      >
        {t('app.skip')}
      </Link>
      <AppBar position="static" color="default" elevation={0} sx={{ borderBottom: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>
        <Toolbar sx={{ gap: 4, flexWrap: 'wrap', py: 2 }}>
          <Link component={NextLink} href="/" color="inherit" underline="hover" variant="h4">
            {t('app.name')}
          </Link>
          {workspace ? (
            <Stack component="nav" direction="row" aria-label={t('app.menu')} sx={{ alignItems: 'center', flexWrap: 'wrap', gap: 2 }}>
              <Typography color="textSecondary">{workspace}</Typography>
              {(['overview', 'trends', 'repositories', 'runs', 'findings', 'publications', 'approvals', 'schedules', 'system'] as const).map((section) => {
                const home = `/w/${workspace}`;
                const href = section === 'overview' ? home : `${home}/${section}`;
                const current = section === 'overview' ? path === home : path.startsWith(href);
                return (
                  <Button key={section} component={NextLink} href={href} size="small" color={current ? 'primary' : 'inherit'} aria-current={current ? 'page' : undefined}>
                    {t(`app.${section}`)}
                  </Button>
                );
              })}
            </Stack>
          ) : null}
          <Box sx={{ flexGrow: 1 }} />
          <Typography color="textSecondary">
            {caller.name}, {t(`role.${caller.role}`)}
          </Typography>
          <LanguageSwitch />
          <Button size="small" color="inherit" onClick={() => void signOut()}>
            {t('app.signOut')}
          </Button>
        </Toolbar>
      </AppBar>
      <Container component="main" id="content" tabIndex={-1} maxWidth="xl" sx={{ py: 6, '&:focus': { outline: 'none' } }}>
        {children}
      </Container>
    </CallerContext>
  );
}
