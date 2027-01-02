import type { TrailEntry } from './generated/model';

/** The page of what a command was about. Null: there is none, or nobody knows it. */
export function trailLink({ command, subject, reference }: Pick<TrailEntry, 'command' | 'subject' | 'reference'>): string | null {
  const [workspace, object] = subject.split('/');
  const base = `/w/${workspace}`;
  const [kind, action] = command.split('.');
  switch (kind) {
    case 'run':
      return action === 'start' ? (reference ? `${base}/runs/${reference}` : null) : `${base}/runs/${object}`;
    case 'finding':
      return action === 'recheck' && reference ? `${base}/runs/${reference}` : `${base}/findings/${object}`;
    case 'patch':
      // The subject of the other commands is the repair, and it has no page of its own.
      return action === 'request' ? `${base}/findings/${object}` : reference ? `${base}/findings/${reference}` : null;
    case 'publication':
      return action === 'prepare' ? (reference ? `${base}/publications/${reference}` : null) : `${base}/publications/${object}`;
    case 'schedule':
      return `${base}/schedules`;
    case 'connection':
      return `${base}/system?tab=connections`;
    case 'alerts':
      return `${base}/system?tab=alerts`;
    case 'approval':
      return `${base}/approvals`;
    default:
      return null;
  }
}

const isDay = (value: string | null): value is string => value !== null && /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(Date.parse(`${value}T00:00:00`));

/** The days as the person means them: in the zone of the browser, the last one included. */
export function trailPeriod(from: string | null, to: string | null): { from?: string; to?: string } {
  const start = isDay(from) ? new Date(`${from}T00:00:00`) : null;
  const end = isDay(to) ? new Date(`${to}T00:00:00`) : null;
  end?.setDate(end.getDate() + 1);
  return { ...(start ? { from: start.toISOString() } : {}), ...(end ? { to: end.toISOString() } : {}) };
}
