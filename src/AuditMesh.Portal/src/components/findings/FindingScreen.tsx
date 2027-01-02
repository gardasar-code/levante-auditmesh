'use client';

import NextLink from 'next/link';
import Alert from '@mui/material/Alert';
import AlertTitle from '@mui/material/AlertTitle';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { AgentText } from '@/components/design/AgentText';
import { BackLink } from '@/components/design/BackLink';
import { Disclosure } from '@/components/design/Disclosure';
import { Facts } from '@/components/design/Facts';
import { PageHeading } from '@/components/design/PageHeading';
import { QueryState } from '@/components/design/QueryState';
import { NeedsRole } from '@/components/design/NeedsRole';
import { Reason } from '@/components/design/Reason';
import { Section } from '@/components/design/Section';
import { SeverityChip, StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { usePageTitle } from '@/components/design/usePageTitle';
import { useCaller } from '@/components/shell/CallerContext';
import { getGetArtifactUrl, useGetFinding } from '@/lib/generated/api';
import type { FindingDetails } from '@/lib/generated/model';
import { canManageRuns, canTriage } from '@/lib/rights';

import { Evidence } from './Evidence';
import { IssuesSection } from './IssuesSection';
import { PatchesSection } from './PatchesSection';
import { canBeRechecked, RecheckSection } from './RecheckSection';
import { TriageForm } from './TriageForm';

export function FindingScreen({ workspace, finding: id }: Readonly<{ workspace: string; finding: string }>) {
  const { t } = useTranslation();
  const finding = useGetFinding(workspace, id);
  usePageTitle(finding.data?.finding.title ?? t('findings.finding'));
  return (
    <QueryState query={finding} heading={<PageHeading href={`/w/${workspace}/findings`} list={t('app.findings')}>{t('findings.finding')}</PageHeading>}>
      {(details) => <Details workspace={workspace} details={details} />}
    </QueryState>
  );
}

/** Texts of the finding come from an agent. They are shown as plain text and are not translated. */
function Details({ workspace, details }: Readonly<{ workspace: string; details: FindingDetails }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const { finding, statement, history, lastCheck } = details;
  const closing = history.at(-1);
  const decides = canTriage(caller.role) || (canManageRuns(caller.role) && canBeRechecked(finding));
  const text = (value: string) => <AgentText>{value}</AgentText>;
  const list = (values: string[]) =>
    values.length === 0 ? t('common.none') : (
      <Stack component="ul" sx={{ m: 0, paddingInlineStart: 5 }}>
        {values.map((value) => (
          <li key={value}>{text(value)}</li>
        ))}
      </Stack>
    );

  return (
    <Stack spacing={8}>
      <Stack spacing={3}>
        <BackLink href={`/w/${workspace}/findings`}>{t('app.findings')}</BackLink>
        <Typography variant="h1" sx={{ overflowWrap: 'anywhere' }}>
          {text(finding.title)}
        </Typography>
        <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
          <StatusChip kind="finding" value={finding.status} resolution={finding.resolution} />
          <SeverityChip value={finding.severity} />
        </Stack>
        <Facts
          inline
          items={[
            [t('findings.repositories'), finding.repositories.join(', ')],
            [t('finding.rule'), <code key="rule">{finding.rule}</code>],
            ...(typeof finding.reproduced === 'boolean' ? [[t('findings.reproduced'), t(finding.reproduced ? 'finding.byTest' : 'finding.byReading')] as const] : []),
            ...(finding.decision ? [[t('findings.decided'), <span key="decision">{t(`decision.${finding.decision.kind}`)}. {t('findings.by', { actor: finding.decision.actor })}, <Time value={finding.decision.at} /></span>] as const]
              : finding.status === 'open' || finding.status === 'regressed' ? [[t('findings.decided'), t('findings.undecided')] as const] : []),
            [t('finding.confidence'), t(`confidence.${finding.confidence}`)],
            [t('finding.firstSeen'), <Time key="first" value={finding.firstObservedAt} />],
            [t('finding.lastConfirmed'), (
              <span key="last">
                <Time value={finding.lastVerifiedAt} />
                {details.confirmedBy ? <>, <Link component={NextLink} href={`/w/${workspace}/runs/${details.confirmedBy}`} aria-label={t('finding.confirmedBy')}>{t('finding.run')}</Link></> : null}
              </span>
            )],
            ...(finding.expiresAt ? [[t('finding.expires'), <Time key="expires" value={finding.expiresAt} />] as const] : []),
          ]}
        />
      </Stack>
      {finding.resolution === 'sameCode' ? <Alert severity="info">{t('finding.sameCode')}</Alert> : null}
      {finding.status === 'resolved' && finding.resolution !== 'sameCode' && closing?.reason ? (
        <Alert severity="info">
          {t('finding.closed')} <Reason text={closing.reason} byPerson />
          {finding.resolution ? null : ` ${t('finding.closedUnknown')}`}
        </Alert>
      ) : null}
      {lastCheck && lastCheck.status !== 'refuted' && finding.status !== 'resolved' ? (
        <Alert severity="warning">
          <AlertTitle>
            {t(lastCheck.status === 'gone' ? 'finding.lastGone' : 'finding.lastUndecided')} <Time value={lastCheck.at} />
          </AlertTitle>
          {lastCheck.reason ? <Typography><Reason text={lastCheck.reason} byAgent /></Typography> : null}
          {lastCheck.missing.length > 0 ? <Disclosure title={t('finding.lastMissing')}>{list(lastCheck.missing)}</Disclosure> : null}
          <Link component={NextLink} href={`/w/${workspace}/runs/${lastCheck.runId}`} color="inherit">
            {t('finding.run')}
          </Link>
        </Alert>
      ) : null}
      {/* On a wide screen the decision stands next to the reasons, elsewhere after the evidence. */}
      <Box sx={{ display: 'grid', columnGap: 8, rowGap: 8, alignItems: 'start', gridTemplateColumns: { xs: 'minmax(0, 1fr)', lg: decides ? 'minmax(0, 1fr) 340px' : 'minmax(0, 1fr)' } }}>
        <Stack spacing={8}>
          <Section title={t('finding.cause')}>
            <Typography sx={{ maxWidth: '75ch' }}>
              {text(statement.rootCause)}
            </Typography>
            {finding.reproduced === false && finding.status !== 'resolved' ? (
              <Typography color="textSecondary" sx={{ maxWidth: '75ch' }}>
                {t('finding.sourceOnly')}
              </Typography>
            ) : null}
            <Facts
              items={[
                [t('finding.expected'), text(statement.expected)],
                [t('finding.observed'), text(statement.observed)],
                [t('finding.trigger'), text(statement.trigger)],
                [t('finding.impact'), text(statement.impact)],
                [t('finding.check'), text(statement.check)],
                [t('finding.assumptions'), list(statement.assumptions)],
                [t('finding.counter'), list(statement.counterEvidence)],
                ...(statement.recommendedVerification ? [[t('finding.recommended'), text(statement.recommendedVerification)] as const] : []),
              ]}
            />
          </Section>
          <Evidence workspace={workspace} finding={finding.id} artifact={statement.artifact} />
          {statement.test ? (
            <Section title={t('finding.test')}>
              <Typography>{t(`finding.testOutcomes.${statement.test.outcome}`)}</Typography>
              <Typography color="textSecondary">
                <Reason text={statement.test.reason} />
              </Typography>
              {statement.test.artifact ? (
                <Button component="a" href={getGetArtifactUrl(workspace, statement.test.artifact)} download variant="outlined" sx={{ alignSelf: 'flex-start' }}>
                  {t('finding.testFile')}
                </Button>
              ) : null}
            </Section>
          ) : null}
        </Stack>
        {decides ? (
          <Stack spacing={8}>
            {canTriage(caller.role) ? <TriageForm workspace={workspace} finding={finding} last={history.at(-1)} /> : null}
            {canManageRuns(caller.role) && canBeRechecked(finding) ? <RecheckSection workspace={workspace} finding={finding} /> : null}
          </Stack>
        ) : null}
      </Box>
      {canTriage(caller.role) ? null : <NeedsRole role="reviewer">{t('finding.decideNeeds')}</NeedsRole>}
      {canTriage(caller.role) && !canManageRuns(caller.role) && canBeRechecked(finding) ? <NeedsRole role="operator">{t('finding.recheckNeeds')}</NeedsRole> : null}
      <PatchesSection workspace={workspace} finding={finding} />
      <IssuesSection workspace={workspace} finding={finding} />
      <Section title={t('finding.history')}>
        <List dense disablePadding>
          {history.toReversed().map((item) => (
            <ListItem key={item.version} disableGutters divider sx={{ gap: 3, flexWrap: 'wrap' }}>
              <StatusChip kind="finding" value={item.status} resolution={item.resolution} />
              {item.decision === 'defect' || item.decision === 'reopened' ? <span>{t(`decision.${item.decision}`)}</span> : null}
              {item.expiresAt ? <span>{t('finding.expires')} <Time value={item.expiresAt} /></span> : null}
              <Time value={item.at} />
              <span>{t('finding.system', { actor: item.actor })}</span>
              {item.reason ? <Reason text={item.reason} byPerson /> : null}
              {item.runId ? (
                <Link component={NextLink} href={`/w/${workspace}/runs/${item.runId}`} aria-label={t('finding.runOf', { version: item.version })}>
                  {t('finding.run')}
                </Link>
              ) : null}
            </ListItem>
          ))}
        </List>
      </Section>
    </Stack>
  );
}
