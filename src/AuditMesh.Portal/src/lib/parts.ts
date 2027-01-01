import type { TFunction } from 'i18next';

const known = 'finding/';

/** The known finding a step looks at again. */
export const findingOf = (key: string): string | null => (key.startsWith(known) ? key.slice(known.length) : null);

const isId = (key: string) => /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(key);

/** What a step is about, in words. The end of an id keeps two of them apart. */
export function partName(key: string, t: TFunction): string {
  const finding = findingOf(key);
  if (finding) {
    return t('work.known', { id: finding.slice(-6) });
  }

  return key === 'all' ? t('work.all') : isId(key) ? t('work.statement', { id: key.slice(-6) }) : key;
}
