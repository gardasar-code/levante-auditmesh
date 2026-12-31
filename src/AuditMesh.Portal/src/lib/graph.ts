import type { LinkView } from './generated/model';

export const maxPictureNodes = 24;

export type LinkState = 'current' | 'consumerOlder' | 'weak' | 'unknown';

/** The same words as in the report. */
export function linkState(link: LinkView): LinkState {
  if (link.consumer === null || link.provider === null) {
    return 'unknown';
  }

  if (link.strength === 'weak') {
    return 'weak';
  }

  if (link.strength !== 'strong') {
    return 'unknown';
  }

  return link.version === 'same' || link.version === 'notVersioned' ? 'current' : link.version === 'consumerOlder' ? 'consumerOlder' : 'unknown';
}

export interface Picture {
  nodes: { id: string; column: number; row: number }[];
  arrows: { consumer: string; provider: string; state: LinkState; count: number }[];
}

const strongest: readonly LinkState[] = ['current', 'consumerOlder', 'weak', 'unknown'];

/** Consumers on the left, their providers to the right of them. In a cycle the columns stop growing at the number of repositories. */
export function layout(links: readonly LinkView[]): Picture {
  const arrows = new Map<string, Picture['arrows'][number]>();
  for (const link of links) {
    if (link.consumer === null || link.provider === null) {
      continue;
    }

    const key = `${link.consumer}>${link.provider}`;
    const state = linkState(link);
    const known = arrows.get(key);
    arrows.set(key, known
      ? { ...known, count: known.count + 1, state: strongest.indexOf(state) < strongest.indexOf(known.state) ? state : known.state }
      : { consumer: link.consumer, provider: link.provider, state, count: 1 });
  }

  const ids = [...new Set([...arrows.values()].flatMap((arrow) => [arrow.consumer, arrow.provider]))].sort();
  const columns = new Map(ids.map((id) => [id, 0]));
  for (let round = 1; round < ids.length; round++) {
    for (const { consumer, provider } of arrows.values()) {
      columns.set(provider, Math.min(ids.length - 1, Math.max(columns.get(provider) ?? 0, (columns.get(consumer) ?? 0) + 1)));
    }
  }

  // Columns that a cycle left empty are closed.
  const used = [...new Set(columns.values())].sort((left, right) => left - right);
  const rows = new Map<number, number>();
  const nodes = ids.map((id) => {
    const column = used.indexOf(columns.get(id) ?? 0);
    const row = rows.get(column) ?? 0;
    rows.set(column, row + 1);
    return { id, column, row };
  });
  return { nodes, arrows: [...arrows.values()] };
}
