'use client';

import NextLink from 'next/link';
import Link from '@mui/material/Link';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { QueryState } from '@/components/design/QueryState';
import { Section } from '@/components/design/Section';
import { Time } from '@/components/design/Time';
import { PlanButton } from '@/components/publications/PlanButton';
import { useCaller } from '@/components/shell/CallerContext';
import { useListIssues, useListPublications, useListPublishTargets } from '@/lib/generated/api';
import type { FindingView, IssueLinkView } from '@/lib/generated/model';
import { isPage } from '@/lib/address';
import { canTriage } from '@/lib/rights';

/** The address comes from another server. Anything but a page is only shown as text. */

export function IssuesSection({ workspace, finding }: Readonly<{ workspace: string; finding: FindingView }>) {
  const { t } = useTranslation();
  const caller = useCaller();
  const issues = useListIssues(workspace, finding.id);
  const targets = useListPublishTargets(workspace);
  // Another plan with the same text would only confuse the one who approves.
  const plans = useListPublications(workspace, { finding: finding.id, limit: 20 });
  const waiting = (plans.data?.items ?? []).filter((item) => item.state === 'planned');
  const fitting = (targets.data ?? []).filter((target) => finding.repositories.every((id) => target.repositories.includes(id)));
  const needsWork = finding.status === 'open' || finding.status === 'regressed';
  const stateOf = (issue: IssueLinkView) =>
    t(issue.missing ? 'issues.missing' : !issue.closed ? 'issues.opened' : needsWork ? 'issues.closedEarly' : 'issues.closed');

  if (targets.isSuccess && targets.data.length === 0 && issues.data?.length === 0) {
    return null;
  }

  return (
    <Section title={t('issues.title')}>
      <QueryState query={issues}>
        {(items) => items.length === 0 ? <Typography>{t('issues.none')}</Typography> : (
          <Stack component="ul" spacing={2} sx={{ m: 0, p: 0, listStyle: 'none' }}>
            {items.map((item) => (
              <Stack component="li" key={item.destination} direction="row" sx={{ gap: 3, flexWrap: 'wrap', overflowWrap: 'anywhere' }}>
                {isPage(item.url) && !item.missing ? (
                  <Link href={item.url} target="_blank" rel="noreferrer">
                    {t('issues.link', { destination: item.destination, id: item.externalId })}
                  </Link>
                ) : (
                  <span>{t('issues.link', { destination: item.destination, id: item.externalId })}</span>
                )}
                <span>{stateOf(item)}</span>
                {item.checkedAt ? <Typography color="textSecondary">{t('issues.checked')} <Time value={item.checkedAt} /></Typography> : null}
              </Stack>
            ))}
          </Stack>
        )}
      </QueryState>
      {waiting.map((plan) => (
        <Typography key={plan.id}>
          <Link component={NextLink} href={`/w/${workspace}/publications/${plan.id}`}>{t('issues.planned', { destination: plan.destination })}</Link>
        </Typography>
      ))}
      {canTriage(caller.role) ? fitting.filter((target) => !waiting.some((plan) => plan.target === target.id)).map((target) => (
        <Stack key={target.id} direction="row" sx={{ gap: 3, alignItems: 'start', flexWrap: 'wrap' }}>
          <Typography>{target.destination}</Typography>
          <PlanButton workspace={workspace} target={target.id} finding={finding.id} />
        </Stack>
      )) : null}
    </Section>
  );
}
