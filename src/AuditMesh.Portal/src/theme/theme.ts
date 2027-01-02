'use client';

import type {} from '@mui/material/themeCssVarsAugmentation';
import { createTheme } from '@mui/material/styles';

// The contrast of every pair of text and background is at least 4.5:1 in both themes. Check it again after a change.
const light = {
  primary: { main: '#0b5cad', dark: '#084785', light: '#e6f0fa', contrastText: '#ffffff' },
  error: { main: '#b3261e' },
  warning: { main: '#8a5300' },
  success: { main: '#0e6b3a' },
  info: { main: '#0b5cad' },
  background: { default: '#f5f5f5', paper: '#ffffff' },
  text: { primary: '#242424', secondary: '#616161' },
  divider: '#e0e0e0',
};

const dark = {
  primary: { main: '#6cb2f7', dark: '#9accfa', light: '#16324d', contrastText: '#0a1a2a' },
  error: { main: '#ff9a94' },
  warning: { main: '#f5b95f' },
  success: { main: '#6fd19a' },
  info: { main: '#6cb2f7' },
  background: { default: '#141414', paper: '#292929' },
  text: { primary: '#ffffff', secondary: '#adadad' },
  divider: '#3d3d3d',
};

/** MUI removes the outline of everything that can be pressed, so the common rule does not reach it. */
const focus = (outlineOffset: number) => ({ '&.Mui-focusVisible': { outline: '2px solid var(--mui-palette-primary-main)', outlineOffset } });

const rem = (px: number) => `${px / 16}rem`;
const labelScale = 0.86;
const type = (size: number, line: number, fontWeight: number) => ({
  fontSize: rem(size),
  lineHeight: rem(line),
  fontWeight,
  letterSpacing: 0,
});

export const theme = createTheme({
  cssVariables: { colorSchemeSelector: 'class' },
  colorSchemes: { light: { palette: light }, dark: { palette: dark } },
  spacing: 4,
  shape: { borderRadius: 8 },
  breakpoints: { values: { xs: 0, sm: 640, md: 1024, lg: 1366, xl: 1920 } },
  typography: {
    fontFamily: 'system-ui, -apple-system, "Segoe UI", Roboto, "Noto Sans", sans-serif',
    h1: type(28, 36, 600),
    h2: type(24, 32, 600),
    h3: type(20, 26, 600),
    h4: type(16, 22, 600),
    body1: type(14, 20, 400),
    body2: type(14, 20, 400),
    subtitle1: type(16, 22, 600),
    subtitle2: type(14, 20, 600),
    button: { ...type(14, 20, 600), textTransform: 'none' },
    caption: type(12, 16, 400),
  },
  transitions: {
    duration: { shortest: 100, shorter: 150, short: 200, standard: 200, enteringScreen: 250, leavingScreen: 150 },
    easing: { easeOut: 'cubic-bezier(0,0,0,1)', easeIn: 'cubic-bezier(1,0,1,1)', easeInOut: 'cubic-bezier(0.33,0,0.67,1)' },
  },
  components: {
    // Without it the rows of a wrapped stack touch and start at different places.
    MuiStack: { defaultProps: { useFlexGap: true } },
    MuiCssBaseline: {
      styleOverrides: {
        'code, pre': { fontFamily: 'ui-monospace, Menlo, Consolas, monospace' },
        ':focus-visible': { outline: '2px solid var(--mui-palette-primary-main)', outlineOffset: 2 },
        '@media (prefers-reduced-motion: reduce)': {
          '*, *::before, *::after': {
            animationDuration: '0.01ms !important',
            animationIterationCount: '1 !important',
            transitionDuration: '0.01ms !important',
            scrollBehavior: 'auto !important',
          },
        },
      },
    },
    MuiButtonBase: { defaultProps: { disableRipple: true }, styleOverrides: { root: focus(2) } },
    // Arrows say that there are more tabs, on a phone too.
    MuiTabs: { defaultProps: { allowScrollButtonsMobile: true } },
    // Their container cuts off what is outside.
    MuiTab: { styleOverrides: { root: focus(-2) } },
    MuiListItemButton: { styleOverrides: { root: focus(-2) } },
    MuiButton: {
      defaultProps: { disableElevation: true },
      styleOverrides: {
        // 44 px for a finger.
        root: { minHeight: 40, '@media (pointer: coarse)': { minHeight: 44 } },
        sizeSmall: { minHeight: 32, '@media (pointer: coarse)': { minHeight: 44 } },
      },
    },
    MuiIconButton: {
      styleOverrides: { root: { '@media (pointer: coarse)': { minWidth: 44, minHeight: 44 } } },
    },
    MuiInputBase: {
      // Below 16 px iOS zooms the page in on focus.
      styleOverrides: { input: { '@media (pointer: coarse)': { fontSize: '1rem' } } },
    },
    MuiPaper: {
      // The colour of the surface shows the depth, not the white overlay of MUI.
      styleOverrides: { root: { backgroundImage: 'none' } },
    },
    MuiPopover: {
      styleOverrides: {
        paper: { borderRadius: 12, boxShadow: '0 0 2px rgba(0,0,0,.12), 0 8px 16px rgba(0,0,0,.14)' },
      },
    },
    MuiDialog: {
      styleOverrides: {
        paper: { borderRadius: 12, boxShadow: '0 0 8px rgba(0,0,0,.20), 0 32px 64px rgba(0,0,0,.24)' },
      },
    },
    MuiCard: {
      defaultProps: { variant: 'outlined' },
      styleOverrides: { root: { borderRadius: 12 } },
    },
    // A label above its field has 12 px. The scale of MUI would make 10.5 px of it.
    MuiInputLabel: {
      styleOverrides: {
        standard: { '&.MuiInputLabel-shrink': { transform: `translate(0, -1.5px) scale(${labelScale})` } },
        outlined: { '&.MuiInputLabel-shrink': { transform: `translate(14px, -9px) scale(${labelScale})` } },
      },
    },
    MuiTableCell: { styleOverrides: { root: { borderBottomColor: 'var(--mui-palette-divider)' } } },
    // A track in the colour of the bar makes nothing look like almost everything.
    MuiLinearProgress: { styleOverrides: { root: { backgroundColor: 'var(--mui-palette-divider)' } } },
    MuiOutlinedInput: {
      styleOverrides: {
        // At least 3:1.
        notchedOutline: ({ theme: t }) => ({
          borderColor: '#616161',
          // The gap in the border is as wide as the label.
          '& legend': { fontSize: `${labelScale}em` },
          ...t.applyStyles('dark', { borderColor: '#adadad' }),
        }),
      },
    },
    MuiLink: { defaultProps: { underline: 'always' } },
  },
});
