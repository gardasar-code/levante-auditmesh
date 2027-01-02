'use client';

import { useRouter } from 'next/navigation';
import NativeSelect from '@mui/material/NativeSelect';
import { useTranslation } from 'react-i18next';

import { localeCookie } from '@/i18n/settings';

function remember(locale: string) {
  document.cookie = `${localeCookie}=${locale}; path=/; max-age=31536000; samesite=lax`;
}

export function LanguageSwitch() {
  const { t, i18n } = useTranslation();
  const router = useRouter();
  return (
    <NativeSelect
      size="small"
      sx={{ flexShrink: 0 }}
      value={i18n.language}
      inputProps={{ 'aria-label': t('app.language') }}
      onChange={(event) => {
        remember(event.target.value);
        router.refresh();
      }}
    >
      <option value="en">English</option>
      <option value="ru">Русский</option>
    </NativeSelect>
  );
}
