'use client';

import { useState } from 'react';
import NextLink from 'next/link';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { AgentText } from '@/components/design/AgentText';
import { Disclosure } from '@/components/design/Disclosure';
import { Facts } from '@/components/design/Facts';
import { Filter } from '@/components/design/Filter';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { SeverityChip, StatusChip } from '@/components/design/StatusChip';
import { useQueryParams } from '@/components/design/useQueryParams';
import { Places } from '@/components/findings/Evidence';
import { useGetStatementEvidence, useListStatements } from '@/lib/generated/api';
import { CandidateStatus, type EvidenceAnchor, type RunStatementView } from '@/lib/generated/model';

import type { TabProps } from './tab';

/** What the agents said, also what did not become a finding. A person can decide what the check could not. */
export function StatementsTab({ workspace, run, live }: Readonly<TabProps>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const status = Object.values(CandidateStatus).find((item) => item === params.get('verdict'));
  const cursor = params.get('cursor') ?? undefined;
  const statements = useListStatements(workspace, run.id, { status, cursor, limit: 25 }, { query: { refetchInterval: live, queryKey: ['statements', workspace, run.id, run.status, status, cursor] } });

  return (
    <Section title={t('statements.title')}>
      <Typography color="textSecondary" sx={{ maxWidth: '75ch' }}>
        {t('statements.help')}
      </Typography>
      <Stack direction="row">
        <Filter
          id="verdict"
          label={t('statements.verdict')}
          value={status ?? ''}
          onChange={(value) => change({ verdict: value, cursor: null })}
          options={[['', t('common.all')], ...Object.values(CandidateStatus).map((item) => [item, t(`status.statement.${item}`)] as const)]}
        />
      </Stack>
      <QueryState query={statements}>
        {(page) => (
          <>
            {page.items.length === 0 ? <Typography>{status ? t('statements.emptyFilter') : t('statements.empty')}</Typography> : null}
            {page.items.map((item) => (
              <Statement key={item.id} workspace={workspace} run={run.id} item={item} />
            ))}
            <Pager next={page.nextCursor} />
          </>
        )}
      </QueryState>
    </Section>
  );
}

function Statement({ workspace, run, item }: Readonly<{ workspace: string; run: string; item: RunStatementView }>) {
  const { t } = useTranslation();
  const [code, setCode] = useState(false);
  const where = ({ path, startLine, endLine }: EvidenceAnchor) => `${path}, ${startLine === endLine ? t('common.line', { line: startLine }) : t('common.lines', { from: startLine, to: endLine })}`;
  return (
    <Card component="article" aria-labelledby={`statement-${item.id}`}>
      <CardContent>
        <Stack spacing={3}>
          <Typography variant="h4" component="h3" id={`statement-${item.id}`} sx={{ overflowWrap: 'anywhere' }}>
            <AgentText>{item.title}</AgentText>
          </Typography>
          <Stack direction="row" sx={{ gap: 2, flexWrap: 'wrap', alignItems: 'center' }}>
            <StatusChip kind="statement" value={item.status} />
            <SeverityChip value={item.severity} />
            {item.finding ? (
              <Link component={NextLink} href={`/w/${workspace}/findings/${item.finding}`}>
                {t('statements.known')}
              </Link>
            ) : null}
          </Stack>
          <Facts
            items={[
              ...(item.reason ? [[t('statements.reason'), <Reason key="reason" text={item.reason} byAgent />] as const] : []),
              ...(item.missing.length > 0
                ? [[
                    t('statements.missing'),
                    <Stack key="missing" component="ul" sx={{ m: 0, paddingInlineStart: 5 }}>
                      {item.missing.map((text) => <li key={text}><AgentText>{text}</AgentText></li>)}
                    </Stack>,
                  ] as const]
                : []),
              ...(item.places.length > 0
                ? [[
                    t('statements.places'),
                    <Stack key="places" component="ul" sx={{ m: 0, p: 0, listStyle: 'none' }}>
                      {item.places.map((place) => <li key={JSON.stringify(place)}>{place.repository}: {where(place)}</li>)}
                    </Stack>,
                  ] as const]
                : []),
            ]}
          />
          {item.artifact ? (
            <Button aria-expanded={code} onClick={() => setCode(!code)} sx={{ alignSelf: 'start' }}>
              {t(code ? 'statements.hideCode' : 'statements.showCode')}
            </Button>
          ) : null}
          {code ? <StatementCode workspace={workspace} run={run} statement={item.id} /> : null}
          <Disclosure title={t('statements.more')}>
            <Facts
              items={[
                [t('finding.rule'), <code key="rule">{item.rule}</code>],
                [t('finding.cause'), <AgentText key="cause">{item.rootCause}</AgentText>],
                [t('finding.trigger'), <AgentText key="trigger">{item.trigger}</AgentText>],
                [t('finding.impact'), <AgentText key="impact">{item.impact}</AgentText>],
              ]}
            />
          </Disclosure>
        </Stack>
      </CardContent>
    </Card>
  );
}

/** The code is asked for only when somebody wants to see it: a page has 25 statements. */
function StatementCode({ workspace, run, statement }: Readonly<{ workspace: string; run: string; statement: string }>) {
  const evidence = useGetStatementEvidence(workspace, run, statement, { query: { staleTime: Infinity } });
  return <QueryState query={evidence}>{(file) => <Places places={file.places} />}</QueryState>;
}
