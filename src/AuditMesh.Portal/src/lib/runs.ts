import type { TFunction } from 'i18next';

import type { RunStatus, RunView } from './generated/model';

const final: readonly RunStatus[] = ['succeeded', 'partial', 'failed', 'cancelled'];

export const isFinal = (status: RunStatus) => final.includes(status);
export const canCancel = (status: RunStatus) => !isFinal(status);
export const canResume = (status: RunStatus) => status === 'blocked' || status === 'deferred';
/** Something was checked, so the audit can end with that. */
export const canFinish = (run: RunView) => canResume(run.status) && (run.results?.checked ?? 0) > 0;

/** A person, a schedule or a git server. */
export function startedBy(run: RunView, t: TFunction): string {
  if (run.scheduleId) {
    return t('runs.schedule', { id: run.scheduleId });
  }

  return run.proposal === null ? run.requestedBy : t('runs.proposal', { by: run.requestedBy, number: run.proposal });
}
