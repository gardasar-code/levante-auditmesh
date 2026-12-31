'use client';

import { useState, useSyncExternalStore } from 'react';
import { usePathname, useRouter, useSearchParams } from 'next/navigation';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { useCaller } from '@/components/shell/CallerContext';
import { addFilter, maxFilterName, maxSavedFilters, readFilters, withoutPage, type SavedFilter } from '@/lib/savedFilters';

import { Filter } from './Filter';

const changed = 'auditmesh-filters';

function subscribe(notify: () => void) {
  window.addEventListener('storage', notify);
  window.addEventListener(changed, notify);
  return () => {
    window.removeEventListener('storage', notify);
    window.removeEventListener(changed, notify);
  };
}

function read(key: string): string | null {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}

/** Filters under a name, in this browser only. A colleague gets the address of the page instead. */
export function SavedFilters({ workspace, screen }: Readonly<{ workspace: string; screen: 'findings' | 'runs' }>) {
  const { t } = useTranslation();
  const router = useRouter();
  const path = usePathname();
  const caller = useCaller();
  const query = withoutPage(useSearchParams().toString());
  const key = `auditmesh.filters.${screen}.${workspace}.${caller.name}`;
  const filters = readFilters(useSyncExternalStore(subscribe, () => read(key), () => null));
  const current = filters.find((item) => item.query === query);
  const [naming, setNaming] = useState(false);
  const [failed, setFailed] = useState(false);

  const store = (next: SavedFilter[]) => {
    try {
      localStorage.setItem(key, JSON.stringify(next));
      setFailed(false);
      setNaming(false);
      window.dispatchEvent(new Event(changed));
    } catch {
      setFailed(true);
    }
  };

  return (
    <Stack direction="row" spacing={2} sx={{ alignItems: 'end' }}>
      {filters.length > 0 ? (
        <Filter
          id="saved"
          label={t('saved.title')}
          value={current?.name ?? ''}
          onChange={(name) => {
            const chosen = filters.find((item) => item.name === name)?.query;
            router.replace(chosen ? `${path}?${chosen}` : path, { scroll: false });
          }}
          options={[['', t('saved.none')], ...filters.map((item) => [item.name, item.name] as const)]}
        />
      ) : null}
      {current ? (
        <Button size="small" onClick={() => store(filters.filter((item) => item !== current))}>
          {t('saved.delete')}
        </Button>
      ) : query ? (
        <Button size="small" onClick={() => setNaming(true)}>
          {t('saved.save')}
        </Button>
      ) : null}
      <Dialog open={naming} onClose={() => setNaming(false)} fullWidth maxWidth="xs" aria-labelledby="saved-title">
        <form
          onSubmit={(event) => {
            event.preventDefault();
            const name = new FormData(event.currentTarget).get('name');
            if (typeof name === 'string' && name.trim()) {
              store(addFilter(filters, { name: name.trim(), query }));
            }
          }}
        >
          <DialogTitle id="saved-title">{t('saved.save')}</DialogTitle>
          <DialogContent>
            <Stack spacing={4}>
              <Typography>{t('saved.help')}</Typography>
              {filters.length >= maxSavedFilters ? <Typography color="error">{t('saved.full', { count: maxSavedFilters })}</Typography> : null}
              {failed ? <Typography role="alert" color="error">{t('saved.failed')}</Typography> : null}
              <TextField name="name" label={t('saved.name')} autoFocus required slotProps={{ htmlInput: { maxLength: maxFilterName } }} />
            </Stack>
          </DialogContent>
          <DialogActions>
            <Button onClick={() => setNaming(false)}>{t('common.cancel')}</Button>
            <Button type="submit" variant="contained" disabled={filters.length >= maxSavedFilters}>
              {t('schedules.save')}
            </Button>
          </DialogActions>
        </form>
      </Dialog>
    </Stack>
  );
}
