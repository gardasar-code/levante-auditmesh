import type { OfferedCapability } from './generated/model';

/** Names come from a foreign server, so they are quoted. JSON is YAML. */
const quote = (value: string) => JSON.stringify(value);

/** Lines for the settings file: approval stays a change somebody reviews. Null when there is nothing to approve. */
export function approvalSnippet(offered: readonly OfferedCapability[]): string | null {
  const open = offered.filter((item) => item.readOnly && (item.approval === 'none' || item.approval === 'changed'));
  return open.length === 0
    ? null
    : ['capabilities:', ...open.flatMap((item) => [`  - ${item.isTool ? 'tool' : 'resource'}: ${quote(item.name)}`, `    digest: ${quote(item.digest)}`, '    arguments: {}'])].join('\n');
}
