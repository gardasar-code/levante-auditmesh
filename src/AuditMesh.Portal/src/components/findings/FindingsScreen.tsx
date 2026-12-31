'use client';

import NextLink from 'next/link';
import FormControl from '@mui/material/FormControl';
import InputLabel from '@mui/material/InputLabel';
import Link from '@mui/material/Link';
import NativeSelect from '@mui/material/NativeSelect';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useTranslation } from 'react-i18next';

import { DataTable } from '@/components/design/DataTable';
import { Pager } from '@/components/design/Pager';
import { QueryState } from '@/components/design/QueryState';
import { SeverityChip, StatusChip } from '@/components/design/StatusChip';
import { Time } from '@/components/design/Time';
import { useQueryParams } from '@/components/design/useQueryParams';
import { useGetWorkspace, useListFindings } from '@/lib/generated/api';
import { FindingStatus, Severity, type ListFindingsParams } from '@/lib/generated/model';

const active: FindingStatus[] = ['open', 'regressed'];

export function FindingsScreen({ workspace }: Readonly<{ workspace: string }>) {
  const { t } = useTranslation();
  const { params, change } = useQueryParams();
  const settings = useGetWorkspace(workspace);
  const status = params.get('status') ?? 'active';
  const severity = params.get('severity') ?? '';
  const repository = params.get('repository') ?? '';
  const known = Object.values(FindingStatus).find((item) => item === status);
  const filter: ListFindingsParams = {
    status: known ? [known] : status === 'all' ? undefined : active,
    severity: Object.values(Severity).filter((item) => item === severity),
    repository: repository || undefined,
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
                      <Link component={NextLink} href={`/w/${workspace}/findings/${item.id}`} lang="en">
                        {item.title}
                      </Link>
                    ),
                  },
                  { title: t('findings.severity'), cell: (item) => <SeverityChip value={item.severity} /> },
                  { title: t('findings.status'), cell: (item) => <StatusChip kind="finding" value={item.status} /> },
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

interface FilterProps {
  id: string;
  label: string;
  value: string;
  options: readonly (readonly [string, string])[];
  onChange: (value: string) => void;
}

function Filter({ id, label, value, options, onChange }: Readonly<FilterProps>) {
  return (
    <FormControl variant="standard" sx={{ minWidth: 180 }}>
      <InputLabel htmlFor={id} shrink>
        {label}
      </InputLabel>
      <NativeSelect id={id} value={value} onChange={(event) => onChange(event.target.value)}>
        {options.map(([option, text]) => (
          <option key={option} value={option}>
            {text}
          </option>
        ))}
      </NativeSelect>
    </FormControl>
  );
}
