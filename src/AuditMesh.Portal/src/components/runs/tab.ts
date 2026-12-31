import type { RunView } from '@/lib/generated/model';

export interface TabProps {
  workspace: string;
  run: RunView;
  /** How often a running audit is read again. */
  live: number | false;
}
