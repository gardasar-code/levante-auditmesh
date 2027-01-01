import NextLink from 'next/link';
import ArrowBack from '@mui/icons-material/ArrowBack';
import Link from '@mui/material/Link';

/** From one object to the list it belongs to. */
export function BackLink({ href, children }: Readonly<{ href: string; children: string }>) {
  return (
    <Link component={NextLink} href={href} sx={{ display: 'inline-flex', alignItems: 'center', gap: 1, minHeight: 24, width: 'fit-content' }}>
      <ArrowBack aria-hidden sx={{ fontSize: 16 }} />
      {children}
    </Link>
  );
}
