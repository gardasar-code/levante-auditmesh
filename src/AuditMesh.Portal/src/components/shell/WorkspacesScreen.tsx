'use client';

import NextLink from 'next/link';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { QueryState } from '@/components/design/QueryState';
import { useListWorkspaces } from '@/lib/generated/api';

export function WorkspacesScreen() {
  const { t } = useTranslation();
  const workspaces = useListWorkspaces();

  return (
    <Stack spacing={4}>
      <Typography variant="h1">{t('workspaces.title')}</Typography>
      <QueryState query={workspaces}>
        {(items) =>
          items.length === 0 ? (
            <Typography>{t('workspaces.empty')}</Typography>
          ) : (
            <Stack spacing={2} sx={{ maxWidth: 480 }}>
              {items.map((item) => (
                <Card key={item.id}>
                  <CardActionArea component={NextLink} href={`/w/${item.id}/runs`}>
                    <CardContent>
                      <Typography variant="h4" component="h2">
                        {item.id}
                      </Typography>
                      <Typography color="textSecondary">{t('workspaces.repositories', { count: item.repositories })}</Typography>
                    </CardContent>
                  </CardActionArea>
                </Card>
              ))}
            </Stack>
          )
        }
      </QueryState>
    </Stack>
  );
}
