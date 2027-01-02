'use client';

import { useEffect, useRef, useState, type ReactNode } from 'react';
import NextLink from 'next/link';
import { useParams, usePathname } from 'next/navigation';
import BugReport from '@mui/icons-material/BugReportOutlined';
import Dashboard from '@mui/icons-material/DashboardOutlined';
import FactCheck from '@mui/icons-material/FactCheckOutlined';
import HowToReg from '@mui/icons-material/HowToRegOutlined';
import Menu from '@mui/icons-material/Menu';
import Schedule from '@mui/icons-material/ScheduleOutlined';
import Send from '@mui/icons-material/SendOutlined';
import Settings from '@mui/icons-material/SettingsOutlined';
import Source from '@mui/icons-material/SourceOutlined';
import TrendingUp from '@mui/icons-material/TrendingUp';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Drawer from '@mui/material/Drawer';
import Link from '@mui/material/Link';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemIcon from '@mui/material/ListItemIcon';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { visuallyHidden } from '@mui/utils';
import { useTranslation } from 'react-i18next';

import { useListApprovals } from '@/lib/generated/api';
import type { Caller } from '@/lib/generated/model';
import { leaveTo } from '@/lib/leave';
import { canTriage } from '@/lib/rights';

import { CallerContext } from './CallerContext';
import { LanguageSwitch } from './LanguageSwitch';

/** What people do every day, what they arrange, and what an administrator looks after. */
const groups = [
  [['overview', Dashboard], ['findings', BugReport], ['runs', FactCheck], ['repositories', Source], ['trends', TrendingUp]],
  [['approvals', HowToReg], ['publications', Send], ['schedules', Schedule]],
  [['system', Settings]],
] as const;

const sideWidth = 232;
const approvalLimit = 50;

async function signOut() {
  await fetch('/api/session', { method: 'DELETE', headers: { 'content-type': 'application/json' } }).catch(() => null);
  leaveTo('/sign-in');
}

export function Shell({ caller, children }: Readonly<{ caller: Caller; children: ReactNode }>) {
  const { t } = useTranslation();
  const { workspace } = useParams<{ workspace?: string }>();
  const [open, setOpen] = useState(false);
  const path = usePathname();
  const shown = useRef(path);
  useEffect(() => {
    // The link of the old page is gone. Without this the keyboard starts again at the top of the document.
    if (shown.current !== path) {
      shown.current = path;
      document.getElementById('content')?.focus({ preventScroll: true });
    }
  }, [path]);
  const name = (
    <Link component={NextLink} href="/" color="inherit" underline="hover" variant="h4">
      {t('app.name')}
    </Link>
  );

  return (
    <CallerContext value={caller}>
      <Link
        href="#content"
        sx={{ position: 'absolute', insetInlineStart: -9999, zIndex: 'tooltip', bgcolor: 'background.paper', p: 2, '&:focus': { insetInlineStart: 8, top: 8 } }}
      >
        {t('app.skip')}
      </Link>
      <Box sx={{ display: { md: workspace ? 'grid' : 'block' }, gridTemplateColumns: `${sideWidth}px minmax(0, 1fr)` }}>
        {workspace ? (
          <Stack
            component="header"
            sx={{ display: { xs: 'none', md: 'flex' }, position: 'sticky', top: 0, height: '100dvh', overflowY: 'auto', bgcolor: 'background.paper', borderInlineEnd: 1, borderColor: 'divider', p: 4, gap: 4 }}
          >
            {name}
            <Sections workspace={workspace} caller={caller} />
            <Account caller={caller} />
          </Stack>
        ) : null}
        <div>
          <Stack
            component="header" direction="row"
            sx={{ display: { md: workspace ? 'none' : 'flex' }, alignItems: 'center', gap: 2, minHeight: 56, px: { xs: 4, sm: 6, md: 8 }, bgcolor: 'background.paper', borderBottom: 1, borderColor: 'divider' }}
          >
            {workspace ? (
              <Button color="inherit" startIcon={<Menu aria-hidden />} aria-haspopup="dialog" onClick={() => setOpen(true)}>
                {t('app.menu')}
              </Button>
            ) : null}
            {name}
            {workspace ? null : (
              <Box sx={{ marginInlineStart: 'auto' }}>
                <Account caller={caller} row />
              </Box>
            )}
          </Stack>
          {workspace ? (
            <Drawer open={open} onClose={() => setOpen(false)} slotProps={{ paper: { 'aria-label': t('app.menu'), role: 'dialog', sx: { width: 'min(320px, 85vw)', p: 4, gap: 4 } } }}>
              <Button color="inherit" onClick={() => setOpen(false)} sx={{ alignSelf: 'end' }}>
                {t('common.close')}
              </Button>
              <Sections workspace={workspace} caller={caller} onGo={() => setOpen(false)} />
              <Account caller={caller} />
            </Drawer>
          ) : null}
          <Box component="main" id="content" tabIndex={-1} sx={{ maxWidth: 1600, px: { xs: 4, sm: 6, md: 8 }, py: 6, '&:focus, &:focus-visible': { outline: 'none' } }}>
            {children}
          </Box>
        </div>
      </Box>
    </CallerContext>
  );
}

function Sections({ workspace, caller, onGo }: Readonly<{ workspace: string; caller: Caller; onGo?: () => void }>) {
  const { t } = useTranslation();
  const path = usePathname();
  const home = `/w/${workspace}`;
  // A program waits for these at most 15 minutes, so they have to be seen from every page.
  const requests = useListApprovals(workspace, { waiting: true, limit: approvalLimit }, { query: { enabled: canTriage(caller.role), refetchInterval: 30_000, retry: false } });
  const waiting = requests.data?.items.filter((item) => item.canDecide).length ?? 0;
  const count = waiting === approvalLimit ? `${approvalLimit}+` : waiting;

  return (
    <Box component="nav" aria-label={t('app.menu')} sx={{ flexGrow: 1 }}>
      <Typography color="textSecondary" sx={{ px: 2, pb: 2, overflowWrap: 'anywhere' }}>
        {workspace}
      </Typography>
      {groups.map((group) => (
        <List key={group[0][0]} dense disablePadding sx={{ '& + &': { mt: 3, pt: 3, borderTop: 1, borderColor: 'divider' } }}>
          {group.map(([section, Icon]) => {
            const href = section === 'overview' ? home : `${home}/${section}`;
            const current = section === 'overview' ? path === home : path.startsWith(href);
            return (
              <ListItem key={section} disablePadding>
                <ListItemButton
                  component={NextLink} href={href} selected={current} aria-current={current ? 'page' : undefined} onClick={onGo}
                  sx={{ borderRadius: 2, px: 2, minHeight: 36, color: current ? 'primary.main' : undefined, '@media (pointer: coarse)': { minHeight: 44 } }}
                >
                  <ListItemIcon sx={{ minWidth: 32, color: 'inherit' }}>
                    <Icon aria-hidden sx={{ fontSize: 20 }} />
                  </ListItemIcon>
                  <ListItemText primary={t(`app.${section}`)} slotProps={{ primary: { sx: { fontWeight: current ? 600 : 400 } } }} />
                  {section === 'approvals' && waiting > 0 ? (
                    <Typography component="span" variant="caption" sx={{ fontWeight: 600, marginInlineStart: 2, px: 2, borderRadius: 4, bgcolor: 'primary.main', color: 'primary.contrastText' }}>
                      <span aria-hidden>{count}</span>
                      <span style={visuallyHidden}>{t('app.waiting', { count })}</span>
                    </Typography>
                  ) : null}
                </ListItemButton>
              </ListItem>
            );
          })}
        </List>
      ))}
    </Box>
  );
}

function Account({ caller, row = false }: Readonly<{ caller: Caller; row?: boolean }>) {
  const { t } = useTranslation();
  return (
    <Stack direction={row ? 'row' : 'column'} sx={{ gap: 2, alignItems: row ? 'center' : 'start', flexWrap: 'wrap' }}>
      <Typography color="textSecondary" sx={{ overflowWrap: 'anywhere' }}>
        {caller.name}, {t(`role.${caller.role}`)}
      </Typography>
      <LanguageSwitch />
      <Button size="small" color="inherit" onClick={() => void signOut()}>
        {t('app.signOut')}
      </Button>
    </Stack>
  );
}
