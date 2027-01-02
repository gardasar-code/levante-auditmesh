'use client';

import Chip, { type ChipProps } from '@mui/material/Chip';
import { useTranslation } from 'react-i18next';

import type { AlertImportStatus, ApprovalStatus as RequestStatus, AuditOutcome, AuditTaskStatus, CandidateStatus, CapabilityApproval, ContextStatus, DeliveryStatus, FindingStatus, PatchStatus, PublicationState, RepositoryCoverage, Resolution, RunStatus, Severity, UnitStatus } from '@/lib/generated/model';

type Color = ChipProps['color'];
type ScheduleStatus = 'active' | 'paused' | 'off';
type AgentStatus = 'ready' | 'paused' | 'unavailable' | 'off';
type ConnectionStatus = 'enabled' | 'disabled' | 'suspended' | 'expired';
/** A tool that can change something cannot be approved at all. */
type ApprovalStatus = CapabilityApproval | 'writes';

const colors = {
  run: { queued: 'default', running: 'info', deferred: 'default', blocked: 'warning', partial: 'warning', succeeded: 'success', failed: 'error', cancelled: 'default' } satisfies Record<RunStatus, Color>,
  finding: { open: 'warning', regressed: 'error', resolved: 'success', acceptedRisk: 'default', falsePositive: 'default', suppressed: 'default' } satisfies Record<FindingStatus, Color>,
  unit: { planned: 'default', checked: 'success', reused: 'success', deferred: 'warning', failed: 'error' } satisfies Record<UnitStatus, Color>,
  statement: { pending: 'default', rejected: 'default', confirmed: 'success', refuted: 'default', inconclusive: 'warning', gone: 'default' } satisfies Record<CandidateStatus, Color>,
  task: { pending: 'default', leased: 'info', completed: 'success', blocked: 'warning', failed: 'error', cancelled: 'default' } satisfies Record<AuditTaskStatus, Color>,
  coverage: { unknown: 'default', incomplete: 'warning', complete: 'success' } satisfies Record<RepositoryCoverage, Color>,
  schedule: { active: 'success', paused: 'warning', off: 'default' } satisfies Record<ScheduleStatus, Color>,
  agent: { ready: 'success', paused: 'warning', unavailable: 'error', off: 'default' } satisfies Record<AgentStatus, Color>,
  connection: { enabled: 'success', disabled: 'default', suspended: 'warning', expired: 'warning' } satisfies Record<ConnectionStatus, Color>,
  approval: { none: 'default', approved: 'success', changed: 'warning', missing: 'warning', writes: 'error' } satisfies Record<ApprovalStatus, Color>,
  outcome: { accepted: 'default', denied: 'warning', waiting: 'default' } satisfies Record<AuditOutcome, Color>,
  request: { waiting: 'info', approved: 'success', refused: 'error', used: 'success', expired: 'default' } satisfies Record<RequestStatus, Color>,
  publication: { planned: 'info', expired: 'default', approved: 'success', refused: 'default', empty: 'default' } satisfies Record<PublicationState, Color>,
  delivery: { pending: 'default', sending: 'info', sent: 'success', superseded: 'default', blocked: 'warning', failed: 'error' } satisfies Record<DeliveryStatus, Color>,
  patch: { requested: 'info', proposed: 'info', failed: 'default', approved: 'info', published: 'success', withdrawing: 'info', withdrawn: 'default', outdated: 'default', blocked: 'warning' } satisfies Record<PatchStatus, Color>,
  import: { accepted: 'success', rejected: 'error' } satisfies Record<AlertImportStatus, Color>,
  context: { received: 'success', unavailable: 'warning', denied: 'error', skipped: 'warning' } satisfies Record<ContextStatus, Color>,
};

const severityColors: Record<Severity, Color> = { info: 'default', low: 'default', medium: 'warning', high: 'error', critical: 'error' };

type Props = { kind: 'run'; value: RunStatus } | { kind: 'finding'; value: FindingStatus; /** What is known about a resolved one. */ resolution?: Resolution | null } | { kind: 'unit'; value: UnitStatus } | { kind: 'task'; value: AuditTaskStatus } | { kind: 'statement'; value: CandidateStatus } | { kind: 'coverage'; value: RepositoryCoverage } | { kind: 'context'; value: ContextStatus }
  | { kind: 'schedule'; value: ScheduleStatus } | { kind: 'agent'; value: AgentStatus } | { kind: 'connection'; value: ConnectionStatus } | { kind: 'approval'; value: ApprovalStatus } | { kind: 'outcome'; value: AuditOutcome } | { kind: 'request'; value: RequestStatus }
  | { kind: 'publication'; value: PublicationState } | { kind: 'delivery'; value: DeliveryStatus } | { kind: 'patch'; value: PatchStatus } | { kind: 'import'; value: AlertImportStatus };

/** The word says everything. The colour only helps to find it. */
export function StatusChip(props: Readonly<Props>) {
  const { t } = useTranslation();
  const color = (colors[props.kind] as Record<string, Color>)[props.value];
  if (props.kind === 'finding' && props.value === 'resolved' && props.resolution) {
    // Green belongs to a repair. Nobody repaired what was refuted.
    return <Chip size="small" variant="outlined" color={props.resolution === 'sameCode' ? 'default' : color} label={t(`status.resolution.${props.resolution}`)} />;
  }

  return <Chip size="small" variant="outlined" color={color} label={t(`status.${props.kind}.${props.value}` as 'status.run.queued')} />;
}

export function SeverityChip({ value }: Readonly<{ value: Severity }>) {
  const { t } = useTranslation();
  // Filled, unlike a status: "medium" and "open" have the same colour and often stand side by side.
  return <Chip size="small" color={severityColors[value]} label={t(`severity.${value}`)} />;
}
