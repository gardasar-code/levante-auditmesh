import { Compatibility, type LinkView } from './generated/model';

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

  // An answer or an event reaches the consumer without an upgrade.
  const isPackage = link.type === 'nuget' || link.type === 'msbuildSdk' || link.type === 'npm';
  return !isPackage || link.version === 'same' || link.version === 'notVersioned' ? 'current' : link.version === 'consumerOlder' ? 'consumerOlder' : 'unknown';
}

/** The worst first. */
export const compatibilities: readonly Compatibility[] = [Compatibility.breaking, Compatibility.unknown, Compatibility.compatible, Compatibility.unchanged, Compatibility.notCompared];

export interface LinkFilter {
  repository?: string;
  /** Which side the repository is on. */
  side?: 'consumer' | 'provider';
  type?: LinkView['type'];
  state?: LinkState;
  compatibility?: Compatibility;
  /** Only links between these. */
  cluster?: readonly string[];
}

export const filterLinks = (links: readonly LinkView[], { repository, side, type, state, compatibility, cluster }: LinkFilter): LinkView[] =>
  links.filter(
    (link) =>
      (!repository || (side !== 'provider' && link.consumer === repository) || (side !== 'consumer' && link.provider === repository)) &&
      (!cluster || [link.consumer, link.provider].some((id) => id !== null && cluster.includes(id))) &&
      (!type || link.type === type) &&
      (!state || linkState(link) === state) &&
      (!compatibility || link.compatibility === compatibility),
  );

export interface Picture {
  nodes: { id: string; column: number; row: number }[];
  arrows: { consumer: string; provider: string; state: LinkState; count: number }[];
}

export const linkStates: readonly LinkState[] = ['current', 'consumerOlder', 'weak', 'unknown'];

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
      ? { ...known, count: known.count + 1, state: linkStates.indexOf(state) < linkStates.indexOf(known.state) ? state : known.state }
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

/** Repositories that are connected with each other in any direction, the largest group first. A repository without a known partner is in none. */
export function clusters(links: readonly LinkView[]): string[][] {
  const group = new Map<string, Set<string>>();
  for (const { consumer, provider } of links) {
    if (consumer === null || provider === null) {
      continue;
    }

    const left = group.get(consumer) ?? new Set([consumer]);
    const right = group.get(provider) ?? new Set([provider]);
    const [large, small] = left.size >= right.size ? [left, right] : [right, left];
    for (const id of small) {
      large.add(id);
    }

    for (const id of large === left ? [...right, consumer] : [...left, provider]) {
      group.set(id, large);
    }
  }

  return [...new Set(group.values())].map((ids) => [...ids].sort()).sort((left, right) => right.length - left.length || left[0]!.localeCompare(right[0]!));
}
