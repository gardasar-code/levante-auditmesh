'use client';

import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Facts } from '@/components/design/Facts';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import type { ContractComparison, GraphPlace, LinkView, SchemaPlace } from '@/lib/generated/model';
import { linkState } from '@/lib/graph';

/** Where a link comes from: the commit, the lines and the version of both sides. */
export function LinkDialog({ link, onClose }: Readonly<{ link: LinkView; onClose: () => void }>) {
  const { t } = useTranslation();
  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="md" aria-labelledby="link-title">
      <DialogTitle id="link-title" sx={{ overflowWrap: 'anywhere' }}>
        {link.contract}
      </DialogTitle>
      {/* The text can be longer than the screen: the keyboard has to reach it to scroll. */}
      <DialogContent tabIndex={0}>
        <Stack spacing={6}>
          <Facts
            items={[
              [t('graph.type'), t(`contract.${link.type}`)],
              [t('graph.state'), t(`link.${linkState(link)}`)],
              [t('graph.origin'), t(`graph.origins.${link.origin}`)],
              ...(link.note ? [[t('graph.note'), <Reason key="note" text={link.note} />] as const] : []),
            ]}
          />
          <Side title={t('graph.consumer')} repository={link.consumer} commit={link.consumerCommit} version={link.consumerVersion} places={link.consumerPlaces} />
          <Side title={t('graph.provider')} repository={link.provider} commit={link.providerCommit} version={link.providerVersion} places={link.providerPlaces} />
          {link.comparisons.map((comparison) => (
            <Comparison key={comparison.basis} comparison={comparison} />
          ))}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{t('common.close')}</Button>
      </DialogActions>
    </Dialog>
  );
}

/** What a program found in two descriptions of the contract. */
function Comparison({ comparison }: Readonly<{ comparison: ContractComparison }>) {
  const { t } = useTranslation();
  const { before, after, changes = [], moreChanges = 0, notCompared = [] } = comparison;
  return (
    <Section title={t(`graph.basis.${comparison.basis}`)}>
      <Facts
        items={[
          [t('graph.compatibility'), t(`compatibility.${comparison.result}`)],
          [t('graph.before'), <Description key="before" place={before} />],
          [t('graph.after'), after ? <Description key="after" place={after} /> : t('graph.gone')],
          ...(notCompared.length > 0 ? [[t('graph.notCompared'), <Reason key="not" text={notCompared.join(' ')} />] as const] : []),
        ]}
      />
      {changes.length > 0 ? (
        <DataTable
          label={t('graph.changes')}
          rows={changes}
          rowKey={(change) => `${change.element} ${change.text}`}
          columns={[
            { title: t('graph.element'), cell: (change) => <code>{change.element}</code> },
            { title: t('graph.effect'), cell: (change) => t(`compatibility.${change.effect}`) },
            { title: t('graph.change'), cell: (change) => <Reason text={change.text} /> },
          ]}
        />
      ) : null}
      {moreChanges > 0 ? <Typography>{t('graph.moreChanges', { count: moreChanges })}</Typography> : null}
      <Typography color="textSecondary">{t('graph.compatibilityHelp')}</Typography>
    </Section>
  );
}

function Description({ place }: Readonly<{ place: SchemaPlace }>) {
  return (
    <>
      <code>
        {place.repository}: {place.path}:{place.line}
      </code>
      {place.version ? ` (${place.version})` : null}
      <br />
      <code>{place.commit}</code>
    </>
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
