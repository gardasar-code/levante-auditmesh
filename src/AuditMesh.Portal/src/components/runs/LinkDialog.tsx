'use client';

import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { Facts } from '@/components/design/Facts';
import { Section } from '@/components/design/Section';
import type { GraphPlace, LinkView } from '@/lib/generated/model';
import { linkState } from '@/lib/graph';

/** Where a link comes from: the commit, the lines and the version of both sides. */
export function LinkDialog({ link, onClose }: Readonly<{ link: LinkView; onClose: () => void }>) {
  const { t } = useTranslation();
  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="md" aria-labelledby="link-title">
      <DialogTitle id="link-title" sx={{ overflowWrap: 'anywhere' }}>
        {link.contract}
      </DialogTitle>
      <DialogContent>
        <Stack spacing={6}>
          <Facts
            items={[
              [t('graph.type'), t(`contract.${link.type}`)],
              [t('graph.state'), t(`link.${linkState(link)}`)],
              [t('graph.origin'), t(`graph.origins.${link.origin}`)],
              ...(link.note ? [[t('graph.note'), <span key="note" lang="en">{link.note}</span>] as const] : []),
            ]}
          />
          <Side title={t('graph.consumer')} repository={link.consumer} commit={link.consumerCommit} version={link.consumerVersion} places={link.consumerPlaces} />
          <Side title={t('graph.provider')} repository={link.provider} commit={link.providerCommit} version={link.providerVersion} places={link.providerPlaces} />
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{t('common.close')}</Button>
      </DialogActions>
    </Dialog>
  );
}

interface SideProps {
  title: string;
  repository: string | null;
  commit: string | null;
  version: string | null;
  places: readonly GraphPlace[];
}

function Side({ title, repository, commit, version, places }: Readonly<SideProps>) {
  const { t } = useTranslation();
  return (
    <Section title={title}>
      <Facts
        items={[
          [t('run.repository'), repository ?? t('graph.outside')],
          ...(commit ? [[t('run.commit'), <code key="commit">{commit}</code>] as const] : []),
          ...(version ? [[t('graph.version'), version] as const] : []),
          [
            t('graph.places'),
            places.length === 0 ? (
              t('graph.noPlaces')
            ) : (
              <Stack key="places" component="ul" sx={{ m: 0, p: 0, listStyle: 'none' }}>
                {places.map((place) => (
                  <Typography key={`${place.path}:${place.line}`} component="li">
                    <code>
                      {place.path}:{place.line}
                    </code>
                  </Typography>
                ))}
              </Stack>
            ),
          ],
        ]}
      />
    </Section>
  );
}
