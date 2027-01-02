import Typography from '@mui/material/Typography';

import { BackLink } from './BackLink';

/** The heading of an object that could not be read, with the way back to its list. */
export function PageHeading({ href, list, children }: Readonly<{ href: string; list: string; children: string }>) {
  return (
    <>
      <BackLink href={href}>{list}</BackLink>
      <Typography variant="h1">{children}</Typography>
    </>
  );
}
