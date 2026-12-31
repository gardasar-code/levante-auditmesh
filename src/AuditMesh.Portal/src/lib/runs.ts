import type { RunStage, RunStatus, TaskView } from './generated/model';

const final: readonly RunStatus[] = ['succeeded', 'partial', 'failed', 'cancelled'];

export const isFinal = (status: RunStatus) => final.includes(status);
export const canCancel = (status: RunStatus) => !isFinal(status);
export const canResume = (status: RunStatus) => status === 'blocked' || status === 'deferred';

export const stages: readonly RunStage[] = ['acquire', 'plan', 'analyze', 'verify', 'reconcile', 'report'];

export interface StageProgress {
  stage: RunStage;
  done: number;
  failed: number;
  total: number;
}

/** Tasks of a later stage are created by the one before, so a total can grow while the run goes on. */
export function progress(tasks: readonly TaskView[]): StageProgress[] {
  return stages.map((stage) => {
    const own = tasks.filter((task) => task.stage === stage);
    return {
      stage,
      done: own.filter((task) => task.status === 'completed').length,
      failed: own.filter((task) => task.status === 'failed').length,
      total: own.length,
    };
  });
}
