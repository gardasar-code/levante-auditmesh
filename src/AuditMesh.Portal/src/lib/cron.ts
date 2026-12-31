export const days = ['MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT', 'SUN'] as const;
export type Day = (typeof days)[number];
export const frequencies = ['daily', 'weekdays', 'weekly', 'custom'] as const;
export type Frequency = (typeof frequencies)[number];

/** What a person chooses. Everything else is an expression they write themselves. */
export interface Plan {
  frequency: Exclude<Frequency, 'custom'>;
  /** "02:30" */
  time: string;
  day: Day;
}

export function toCron({ frequency, time, day }: Plan): string {
  const [hour, minute] = time.split(':').map(Number);
  const start = `0 ${minute} ${hour}`;
  return frequency === 'daily' ? `${start} * * ?` : `${start} ? * ${frequency === 'weekdays' ? 'MON-FRI' : day}`;
}

/** Null when the expression says something the simple choice cannot. */
export function readCron(cron: string): Plan | null {
  const match = /^0 (\d{1,2}) (\d{1,2}) (?:\* \* \?|\? \* ([A-Z-]+))$/.exec(cron.trim());
  if (!match || Number(match[1]) > 59 || Number(match[2]) > 23) {
    return null;
  }

  const time = `${match[2]!.padStart(2, '0')}:${match[1]!.padStart(2, '0')}`;
  const day = days.find((item) => item === match[3]);
  return match[3] === undefined ? { frequency: 'daily', time, day: 'MON' }
    : match[3] === 'MON-FRI' ? { frequency: 'weekdays', time, day: 'MON' }
      : day ? { frequency: 'weekly', time, day } : null;
}

/** 5 January 2026 is a Monday. */
export const dayName = (day: Day, locale: string) =>
  new Intl.DateTimeFormat(locale, { weekday: 'long', timeZone: 'UTC' }).format(Date.UTC(2026, 0, 5 + days.indexOf(day)));

/** The clock of another place, with its offset: on the nights of a clock change the offset is the difference. */
export function formatIn(value: string, locale: string, timeZone: string): string {
  const format: Intl.DateTimeFormatOptions = { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZoneName: 'shortOffset' };
  try {
    return new Intl.DateTimeFormat(locale, { ...format, timeZone }).format(new Date(value));
  } catch {
    // The API knows more names of time zones than this browser.
    return new Intl.DateTimeFormat(locale, { ...format, timeZone: 'UTC' }).format(new Date(value));
  }
}

export const ownTimeZone = () => new Intl.DateTimeFormat().resolvedOptions().timeZone;
