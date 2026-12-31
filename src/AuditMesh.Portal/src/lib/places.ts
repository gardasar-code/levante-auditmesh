import type { Place } from './generated/model';

const roles = ['statement', 'evidence', 'contradiction'] as const;

export interface CitedPlace {
  place: Place;
  /** Who refers to it. The analysis and the independent check often name the same lines. */
  roles: (typeof roles)[number][];
}

export function groupPlaces(places: readonly Place[]): CitedPlace[] {
  const grouped = new Map<string, CitedPlace>();
  for (const place of places) {
    const { repository, path, startLine, endLine } = place.anchor;
    const key = JSON.stringify([repository, path, startLine, endLine]);
    const cited = grouped.get(key) ?? { place, roles: [] };
    const role = roles.find((item) => item === place.role);
    if (role && !cited.roles.includes(role)) {
      cited.roles.push(role);
    }

    grouped.set(key, cited);
  }

  return [...grouped.values()];
}
