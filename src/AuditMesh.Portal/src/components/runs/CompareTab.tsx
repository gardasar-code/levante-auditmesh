'use client';

import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Filter } from '@/components/design/Filter';
import { PagedTable } from '@/components/design/PagedTable';
import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { SeverityChip, StatusChip } from '@/components/design/StatusChip';
import { formatTime } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { getGetComparisonReportUrl, useCompareRuns, useListRuns } from '@/lib/generated/api';
import type { LinkView, RunComparison, RunView, UnitCounts } from '@/lib/generated/model';
import { linkState } from '@/lib/graph';
import { isFinal } from '@/lib/runs';

import type { TabProps } from './tab';

const limit = 200;

/** Earlier audits that have something in common with this one. That of a proposed change is no state of the branch. */
export const comparable = (run: RunView, runs: readonly RunView[]): RunView[] =>
  runs.filter((item) => item.proposal === null && item.repair === null && item.finishedAt !== null && run.finishedAt !== null && Date.parse(item.finishedAt) < Date.parse(run.finishedAt) && item.repositories.some((id) => run.repositories.includes(id)));

export function CompareTab({ workspace, run }: Readonly<TabProps>) {
  const { t, i18n } = useTranslation();
  const { params, change } = useQueryParams();
  const runs = useListRuns(workspace, { limit });
  const compares = run.proposal === null && run.repair === null;
  // The list begins with the newest, so without a choice it is the audit right before this one.
  const earlier = comparable(run, runs.data?.items ?? []);
  const base = params.get('base') ?? earlier[0]?.id ?? '';
  const comparison = useCompareRuns(workspace, run.id, base, { query: { enabled: compares && base !== '' && isFinal(run.status) } });
  if (!isFinal(run.status)) {
    return <Typography>{t('compare.pending')}</Typography>;
  }

  if (!compares) {
    return <Typography>{t('compare.noState')}</Typography>;
  }

  return (
    <Stack spacing={8}>
      <Section title={t('compare.title')}>
        <Typography color="textSecondary">{t('compare.help')}</Typography>
        <QueryState query={runs}>
          {() => {
            // The same moment as in the list of audits and in the title of the page.
            const options = earlier.map((item) => [item.id, `${formatTime(item.createdAt, i18n.language)}, ${t(`mode.${item.mode}`)}, ${t(`status.run.${item.status}`)}`] as const);
            return earlier.length === 0 && !base ? (
              <Typography>{t('compare.none')}</Typography>
            ) : (
              <Stack direction="row" sx={{ gap: 4, flexWrap: 'wrap', alignItems: 'end' }}>
                <Filter
                  id="base"
                  label={t('compare.base')}
                  value={base}
                  onChange={(value) => change({ base: value, findings: null, links: null })}
                  options={[...options, ...(base && !earlier.some((item) => item.id === base) ? [[base, base] as const] : [])]}
                />
                {comparison.data ? (
                  <Button component="a" href={getGetComparisonReportUrl(workspace, run.id, base)} download variant="outlined">
                    {t('run.reportMarkdown')}
                  </Button>
                ) : null}
              </Stack>
            );
          }}
        </QueryState>
      </Section>
      {base ? <QueryState query={comparison}>{(data) => <Differences workspace={workspace} data={data} />}</QueryState> : null}
    </Stack>
  );
}

function Differences({ workspace, data }: Readonly<{ workspace: string; data: RunComparison }>) {
  const { t, i18n } = useTranslation();
  const share = (units: UnitCounts) => t('run.stageCount', { done: units.checked + units.reused, total: units.planned + units.checked + units.reused + units.deferred + units.failed });
  const complete = data.base.status === 'succeeded' && data.run.status === 'succeeded';
  const commit = (value: string | null) => (value ? <code>{value.slice(0, 12)}</code> : t('common.unknown'));
  const links = data.links;
  const rows: { kind: 'added' | 'removed' | 'changed'; link: LinkView; before?: LinkView }[] = links
    ? [...links.added.map((link) => ({ kind: 'added' as const, link })), ...links.removed.map((link) => ({ kind: 'removed' as const, link })), ...links.changed.map(({ before, after }) => ({ kind: 'changed' as const, link: after, before }))]
    : [];
  const versions = (link: LinkView) => [link.consumerVersion, link.providerVersion].filter(Boolean).join(' / ');
  const describe = (link: LinkView) => [t(`link.${linkState(link)}`), versions(link)].filter(Boolean).join(', ');

  return (
    <>
      <Section title={t('compare.both')}>
        {complete ? null : (
          <Alert severity="warning" role="status">
            {t('compare.partial')}
          </Alert>
        )}
        <DataTable
          label={t('compare.both')}
          rows={[
            [t('run.created'), formatTime(data.base.createdAt, i18n.language), formatTime(data.run.createdAt, i18n.language)],
            [t('run.finished'), formatTime(data.base.finishedAt!, i18n.language), formatTime(data.run.finishedAt!, i18n.language)],
            [t('runs.mode'), t(`mode.${data.base.mode}`), t(`mode.${data.run.mode}`)],
            [t('runs.status'), t(`status.run.${data.base.status}`), t(`status.run.${data.run.status}`)],
            [t('compare.units'), share(data.baseUnits), share(data.units)],
            [t('overview.open'), data.baseOpen, data.open],
          ] as const}
          rowKey={([name]) => String(name)}
          columns={[
            { title: t('trends.measure'), cell: ([name]) => name },
            { title: t('compare.first'), cell: ([, first]) => first },
            { title: t('compare.second'), cell: ([, , second]) => second },
          ]}
        />
        <DataTable
          label={t('run.commits')}
          rows={data.repositories}
          rowKey={(item) => item.repository}
          columns={[
            { title: t('run.repository'), cell: (item) => item.repository },
            { title: t('compare.first'), cell: (item) => commit(item.baseCommit) },
            { title: t('compare.second'), cell: (item) => commit(item.commit) },
          ]}
        />
        {data.onlyInBase.length + data.onlyInRun.length > 0 ? <Typography>{t('compare.leftOut', { list: [...data.onlyInBase, ...data.onlyInRun].join(', ') })}</Typography> : null}
      </Section>
      <Section title={t('compare.findings')}>
        <Typography color="textSecondary">{t('compare.findingsHelp')}</Typography>
        {data.findings.length === 0 ? (
          <Typography>{t('compare.noFindings')}</Typography>
        ) : (
          <PagedTable
            name="findings"
            label={t('compare.findings')}
            rows={data.findings}
            rowKey={(item) => item.finding.id}
            columns={[
              {
                title: t('findings.finding'),
                cell: ({ finding }) => (
                  <Link component={NextLink} href={`/w/${workspace}/findings/${finding.id}`} lang="en">
                    {finding.title}
                  </Link>
                ),
              },
              { title: t('findings.severity'), cell: ({ finding }) => <SeverityChip value={finding.severity} /> },
              { title: t('compare.first'), cell: (item) => (item.before ? <StatusChip kind="finding" value={item.before} /> : t('compare.unknownThen')) },
              { title: t('compare.second'), cell: (item) => <StatusChip kind="finding" value={item.after} resolution={item.finding.resolution} /> },
            ]}
          />
        )}
      </Section>
      {data.remaining.count > 0 ? (
        <Section title={t('compare.remaining', { count: data.remaining.count })}>
          <Typography color="textSecondary">{t('compare.remainingHelp')}</Typography>
          {data.remaining.count > data.remaining.first.length ? <Typography>{t('compare.remainingShown', { count: data.remaining.first.length })}</Typography> : null}
          <DataTable
            label={t('compare.remaining', { count: data.remaining.count })}
            rows={data.remaining.first}
            rowKey={(item) => item.id}
            columns={[
              {
                title: t('findings.finding'),
                cell: (item) => (
                  <Link component={NextLink} href={`/w/${workspace}/findings/${item.id}`} lang="en">
                    {item.title}
                  </Link>
                ),
              },
              { title: t('findings.severity'), cell: (item) => <SeverityChip value={item.severity} /> },
              { title: t('compare.verified'), cell: (item) => formatTime(item.lastVerifiedAt, i18n.language) },
            ]}
          />
        </Section>
      ) : null}
      <Section title={t('compare.links')}>
        {links ? (
          <>
            <Typography>{t('compare.linkCounts', { added: links.added.length, removed: links.removed.length, changed: links.changed.length, same: links.same })}</Typography>
            {links.notCompared > 0 ? <Typography>{t('compare.linksLeftOut', { count: links.notCompared })}</Typography> : null}
            {rows.length > 0 ? (
              <PagedTable
                name="links"
                label={t('compare.links')}
                rows={rows}
                rowKey={({ kind, link }) => `${kind} ${link.consumer} ${link.provider} ${link.type} ${link.contract}`}
                columns={[
                  { title: t('compare.change'), cell: ({ kind }) => t(`compare.kinds.${kind}`) },
                  { title: t('graph.consumer'), cell: ({ link }) => link.consumer ?? t('graph.outside') },
                  { title: t('graph.provider'), cell: ({ link }) => link.provider ?? t('graph.outside') },
                  { title: t('graph.contract'), cell: ({ link }) => `${link.contract} (${t(`contract.${link.type}`)})` },
                  { title: t('compare.first'), cell: ({ kind, link, before }) => (kind === 'added' ? t('common.none') : describe(before ?? link)) },
                  { title: t('compare.second'), cell: ({ kind, link }) => (kind === 'removed' ? t('common.none') : describe(link)) },
                ]}
              />
            ) : null}
          </>
        ) : (
          <Typography>{t('compare.noGraph')}</Typography>
        )}
      </Section>
    </>
  );
}
