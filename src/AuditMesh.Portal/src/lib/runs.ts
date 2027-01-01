import type { TFunction } from 'i18next';

import type { RunStage, RunStatus, RunView, TaskView } from './generated/model';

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

export const stages: readonly RunStage[] = ['acquire', 'plan', 'analyze', 'verify', 'reconcile', 'report', 'repair'];

export interface StageProgress {
  stage: RunStage;
  done: number;
  failed: number;
  total: number;
}

/** Tasks of a later stage are created by the one before, so a total can grow while the run goes on. */
export function progress(tasks: readonly TaskView[], repair = false): StageProgress[] {
  // A run either audits or writes a repair.
  const fitting = stages.filter((stage) => stage === 'acquire' || (stage === 'repair') === repair);
  return fitting.map((stage) => {
    const own = tasks.filter((task) => task.stage === stage);
    return {
      stage,
      done: own.filter((task) => task.status === 'completed').length,
      failed: own.filter((task) => task.status === 'failed').length,
      total: own.length,
    };
  });
}
