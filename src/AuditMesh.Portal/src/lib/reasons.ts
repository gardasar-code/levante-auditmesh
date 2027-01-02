import { reasons } from '@/i18n/reasons';

const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** The first letters are enough to skip almost all others. */
const known = reasons.map(([source, russian]) => {
  const names = [...source.matchAll(/\{(\w+)\}/g)].map((match) => match[1]!);
  const pattern = source.split(/\{\w+\}/).map(escape).join('(.+?)');
  return { names, russian, pattern: new RegExp(`^${pattern}(?= |$)`, 's') };
});

/** A reason of the API in Russian. It can have several sentences. Null: a part of it is not known, so all of it stays as it is. */
export function translateReason(text: string): string | null {
  const parts: string[] = [];
  let rest = text.trim();
  while (rest) {
    let best: { length: number; text: string } | null = null;
    for (const { names, russian, pattern } of known) {
      const match = pattern.exec(rest);
      if (match && match[0].length > (best?.length ?? 0)) {
        best = { length: match[0].length, text: russian.replace(/\{(\w+)\}/g, (_, name: string) => match[names.indexOf(name) + 1] ?? '') };
      }
    }

    if (!best) {
      return null;
    }

    parts.push(best.text);
    rest = rest.slice(best.length).trim();
  }

  return parts.length > 0 ? parts.join(' ') : null;
}
