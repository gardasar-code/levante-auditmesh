'use client';

import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { Disclosure } from '@/components/design/Disclosure';
import { Facts } from '@/components/design/Facts';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { getGetArtifactUrl, useGetEvidence } from '@/lib/generated/api';
import type { Place } from '@/lib/generated/model';
import { groupPlaces, type CitedPlace } from '@/lib/places';
import { ApiError } from '@/lib/request';

/** The file has the hash the finding refers to, so what is shown here is what was checked. */
export function Evidence({ workspace, finding, artifact }: Readonly<{ workspace: string; finding: string; artifact: string }>) {
  const { t } = useTranslation();
  const evidence = useGetEvidence(workspace, finding, { query: { queryKey: ['evidence', workspace, finding, artifact], staleTime: Infinity } });

  return (
    <Section title={t('finding.evidence')}>
      <Typography color="textSecondary">{t('finding.evidenceHelp')}</Typography>
      {evidence.error instanceof ApiError && evidence.error.status === 404 ? (
        <Typography>{t('finding.evidenceMissing')}</Typography>
      ) : (
        <QueryState query={evidence}>
          {(file) => (
            <>
              <Places places={file.places} />
              <Button component="a" href={getGetArtifactUrl(workspace, artifact)} download={`evidence-${finding}.json`} variant="outlined" sx={{ alignSelf: 'start' }}>
                {t('finding.evidenceFile')}
              </Button>
            </>
          )}
        </QueryState>
      )}
    </Section>
  );
}

export function Places({ places }: Readonly<{ places: readonly Place[] }>) {
  const shown = groupPlaces(places);
  return (
    <Box sx={{ display: 'grid', gap: 4, alignItems: 'start', gridTemplateColumns: { xs: 'minmax(0, 1fr)', xl: shown.length > 1 ? 'repeat(2, minmax(0, 1fr))' : 'minmax(0, 1fr)' } }}>
      {shown.map((item) => (
        <PlaceCard key={JSON.stringify(item.place.anchor)} cited={item} />
      ))}
    </Box>
  );
}

function PlaceCard({ cited: { place: { anchor, excerpt }, roles } }: Readonly<{ cited: CitedPlace }>) {
  const { t } = useTranslation();
  const { startLine, endLine } = anchor;
  const where = startLine === endLine ? t('common.line', { line: startLine }) : t('common.lines', { from: startLine, to: endLine });
  const name = `${anchor.repository}: ${anchor.path}, ${where}`;

  return (
    <Card component="article" aria-label={name}>
      <CardContent>
        <Stack spacing={3}>
          <Typography variant="h4" component="h3" sx={{ overflowWrap: 'anywhere' }}>
            {name}
          </Typography>
          <Typography color="textSecondary">{roles.map((role) => t(`finding.places.${role}`)).join(', ')}</Typography>
          <Box
            component="pre"
            tabIndex={0}
            role="region"
            aria-label={name}
            sx={{ m: 0, p: 3, overflow: 'auto', maxHeight: 480, bgcolor: 'background.default', borderRadius: 1, border: 1, borderColor: 'divider' }}
          >
            {excerpt.split('\n').map((line, index) => (
              <Box key={index} component="span" sx={{ display: 'block' }}>
                <Box component="span" sx={{ display: 'inline-block', minWidth: '4ch', marginInlineEnd: 3, textAlign: 'end', color: 'text.secondary', userSelect: 'none' }}>
                  {startLine + index}
                </Box>
                {line}
              </Box>
            ))}
          </Box>
          <Disclosure title={t('finding.exactPlace')}>
          <Facts
            items={[
              [t('run.commit'), <code key="commit">{anchor.commit}</code>],
              ...(anchor.symbol ? [[t('finding.symbol'), <code key="symbol">{anchor.symbol}</code>] as const] : []),
              ['SHA-256', <code key="hash">{anchor.sha256}</code>],
            ]}
          />
          </Disclosure>
        </Stack>
      </CardContent>
    </Card>
  );
}
