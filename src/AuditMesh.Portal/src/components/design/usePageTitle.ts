import { useEffect } from 'react';

/** The server knows only the kind of the page. With its object two tabs and two entries of the history differ. */
export function usePageTitle(title: string) {
  useEffect(() => {
    document.title = `${title} · Levante.AuditMesh`;
  }, [title]);
}
