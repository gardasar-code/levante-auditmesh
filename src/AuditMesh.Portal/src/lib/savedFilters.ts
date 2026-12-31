export interface SavedFilter {
  name: string;
  /** The address of the list without its page. */
  query: string;
}

export const maxSavedFilters = 20;
export const maxFilterName = 60;

const isFilter = (item: unknown): item is SavedFilter =>
  typeof item === 'object' && item !== null && 'name' in item && 'query' in item && typeof item.name === 'string' && typeof item.query === 'string';

/** The storage of a browser can hold anything: what does not fit is left out. */
export function readFilters(text: string | null): SavedFilter[] {
  try {
    const value: unknown = JSON.parse(text ?? '[]');
    return Array.isArray(value) ? value.filter(isFilter).slice(0, maxSavedFilters) : [];
  } catch {
    return [];
  }
}

/** The same name replaces the earlier filter. */
export const addFilter = (filters: readonly SavedFilter[], added: SavedFilter): SavedFilter[] =>
  [...filters.filter((item) => item.name !== added.name), added].sort((left, right) => left.name.localeCompare(right.name));

/** A saved filter always begins with the first page. */
export function withoutPage(query: string): string {
  const params = new URLSearchParams(query);
  params.delete('cursor');
  params.sort();
  return params.toString();
}
