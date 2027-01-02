'use client';

import NextLink from 'next/link';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { AgentText } from '@/components/design/AgentText';
import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { readSince, Since } from '@/components/design/Since';
import { SavedFilters } from '@/components/design/SavedFilters';
import { SeverityChip, StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetWorkspace, useListFindings } from '@/lib/generated/api';
import { ListFindingsSort, FindingStatus, Severity, type ListFindingsParams, type PlaceView } from '@/lib/generated/model';

const active: FindingStatus[] = ['open', 'regressed'];

/** The repository has its own column. */
const placeText = (place: PlaceView) => `${place.path}:${place.line}`;

export function FindingsScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const settings = useGetWorkspace(workspace);
  const status = params.get('status') ?? 'active';
  const severity = params.get('severity') ?? '';
  const repository = params.get('repository') ?? '';
  const text = params.get('text') ?? '';
  const run = params.get('run') ?? '';
  const repair = params.get('repairWaiting') === 'true';
  const decided = ['true', 'false'].find((item) => item === params.get('decided')) ?? '';
  const sort = params.get('sort') === 'severity' ? ListFindingsSort.severity : ListFindingsSort.newest;
  const known = Object.values(FindingStatus).find((item) => item === status);
  const filter: ListFindingsParams = {
    status: known ? [known] : status === 'all' ? undefined : active,
    severity: Object.values(Severity).filter((item) => item === severity),
    repository: repository || undefined,
    text: text || undefined,
    newSince: readSince(params, 'newSince'),
    changedSince: readSince(params, 'changedSince'),
    run: run || undefined,
    endsBefore: readSince(params, 'endsBefore'),
    repairWaiting: repair || undefined,
    decided: decided === '' ? undefined : decided === 'true',
    sort: sort === ListFindingsSort.newest ? undefined : sort,
    cursor: params.get('cursor') ?? undefined,
    limit: 25,
  };
  const findings = useListFindings(workspace, filter);

  return (
    <Stack spacing={4}>
      <Typography variant="h1">{t('findings.title')}</Typography>
      <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap' }}>
        <Filter
          id="status"
          label={t('findings.status')}
          value={status}
          onChange={(value) => change({ status: value === 'active' ? null : value, cursor: null })}
          options={[['active', t('findings.active')], ['all', t('common.all')], ...Object.values(FindingStatus).map((item) => [item, t(`status.finding.${item}`)] as const)]}
        />
        <Filter
          id="severity"
          label={t('findings.severity')}
          value={severity}
          onChange={(value) => change({ severity: value, cursor: null })}
          options={[['', t('common.all')], ...Object.values(Severity).reverse().map((item) => [item, t(`severity.${item}`)] as const)]}
        />
        <Filter
          id="repository"
          label={t('findings.repository')}
          value={repository}
          onChange={(value) => change({ repository: value, cursor: null })}
          options={[['', t('common.all')], ...(settings.data?.repositories ?? []).map((item) => [item.id, item.id] as const)]}
        />
        <Filter
          id="decided"
          label={t('findings.decided')}
          value={decided}
          // With a decision most findings are no longer open.
          onChange={(value) => change({ decided: value, cursor: null, ...(value === 'true' && status === 'active' ? { status: 'all' } : {}) })}
          options={[['', t('common.all')], ['false', t('findings.undecided')], ['true', t('findings.withDecision')]]}
        />
        <Filter
          id="sort"
          label={t('findings.sort')}
          value={sort}
          onChange={(value) => change({ sort: value === ListFindingsSort.newest ? null : value, cursor: null })}
          options={Object.values(ListFindingsSort).map((item) => [item, t(`findings.sorts.${item}`)] as const)}
        />
        <SavedFilters workspace={workspace} screen="findings" />
        <Since name="newSince" />
        <Since name="changedSince" />
        <Since name="endsBefore" />
        {repair ? <Chip label={t('filter.repairWaiting')} onDelete={() => change({ repairWaiting: null, cursor: null })} sx={{ alignSelf: 'end' }} /> : null}
        {run ? <Chip label={t('filter.run')} onDelete={() => change({ run: null, cursor: null })} sx={{ alignSelf: 'end' }} /> : null}
        <Stack
          component="form"
          role="search"
          direction="row"
          spacing={2}
          sx={{ alignItems: 'end' }}
          onSubmit={(event) => {
            event.preventDefault();
            const value = new FormData(event.currentTarget).get('text');
            change({ text: typeof value === 'string' ? value.trim() : null, cursor: null });
          }}
        >
          {/* The key starts the field again when the address changes, for example by the link in the menu. */}
          <TextField key={text} name="text" type="search" variant="standard" label={t('findings.text')} defaultValue={text} slotProps={{ htmlInput: { maxLength: 100 }, inputLabel: { shrink: true } }} />
          <Button type="submit" size="small">
            {t('findings.search')}
          </Button>
        </Stack>
      </Stack>
      <QueryState query={findings}>
        {(page) => (
          <>
            {page.items.length === 0 ? (
              <Typography>{t('findings.empty')}</Typography>
            ) : (
              <DataTable
                label={t('findings.title')}
                rows={page.items}
                rowKey={(item) => item.id}
                columns={[
                  {
                    title: t('findings.finding'),
                    cell: (item) => (
                      <Stack spacing={1} sx={{ alignItems: 'start' }}>
                        <Link component={NextLink} href={`/w/${workspace}/findings/${item.id}`}>
                          <AgentText>{item.title}</AgentText>
                        </Link>
                        {item.places?.[0] ? <Typography variant="body2" color="textSecondary" sx={{ overflowWrap: 'anywhere' }}>{placeText(item.places[0])}{item.places.length > 1 ? ` ${t('findings.morePlaces', { count: item.places.length - 1 })}` : ''}</Typography> : null}
                      </Stack>
                    ),
                  },
                  { title: t('findings.severity'), cell: (item) => <SeverityChip value={item.severity} /> },
                  { title: t('findings.reproduced'), cell: (item) => (typeof item.reproduced === 'boolean' ? t(item.reproduced ? 'finding.byTest' : 'finding.byReading') : null) },
                  { title: t('findings.status'), cell: (item) => (
                    <Stack spacing={1} sx={{ alignItems: 'start' }}>
                      <StatusChip kind="finding" value={item.status} resolution={item.resolution} />
                      {item.decision?.kind === 'defect' || item.decision?.kind === 'reopened' ? <span>{t(`decision.${item.decision.kind}`)}</span> : null}
                      {item.decision ? <span>{t('findings.by', { actor: item.decision.actor })}</span> : null}
                      {item.expiresAt ? <span>{t('finding.expires')} <Time value={item.expiresAt} /></span> : null}
                    </Stack>
                  ) },
                  { title: t('findings.repositories'), cell: (item) => item.repositories.join(', ') },
                  { title: t('findings.verified'), cell: (item) => <Time value={item.lastVerifiedAt} /> },
                ]}
              />
            )}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
    </Stack>
  );
}
