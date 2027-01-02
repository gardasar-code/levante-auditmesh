import type { Caller, CoverageView, EvidenceFile, FindingDetails, LinkView, OverviewView, RepositoryState, RunComparison, RunDetails, RunView, TrendsView, WorkspaceView } from '@/lib/generated/model';

export const at = '2026-01-05T09:00:00Z';
const commit = 'a'.repeat(40);

export const caller = (role: Caller['role']): Caller => ({ name: 'tester', role, workspaces: ['shop'] });

export const run = (changes: Partial<RunView> = {}): RunView => ({
  id: 'run-1', workspace: 'shop', repositories: ['orders-api'], mode: 'full', trigger: 'manual', scheduleId: null, requestedBy: 'tester', proposal: null, repair: null, status: 'succeeded',
  statusReason: null, cancelRequested: false, cancelledBy: null, createdAt: at, startedAt: at, finishedAt: at, traceId: null, ...changes,
});

export const details = (changes: Partial<RunView> = {}): RunDetails => ({
  run: run(changes),
  snapshots: [{ repository: 'orders-api', ref: 'main', commit, baseline: null, fullReason: 'The history was rewritten.' }],
  budget: { agent: { provider: 'fake', model: null }, calls: 3, maxCalls: 200, countedTokens: 48000, maxTokens: 2000000 },
  stages: [
    { stage: 'acquire', pending: 0, running: 0, completed: 1, failed: 0, blocked: 0, cancelled: 0 },
    { stage: 'analyze', pending: 1, running: 0, completed: 1, failed: 1, blocked: 0, cancelled: 0 },
    { stage: 'report', pending: 0, running: 0, completed: 0, failed: 0, blocked: 0, cancelled: 0 },
  ],
  waiting: null,
  reports: (['json', 'markdown'] as const).map((format) => ({ format, sha256: 'b'.repeat(64), expiresAt: at, removed: false })),
});

export const coverage = (units: Partial<CoverageView['units']> = {}): CoverageView => ({
  units: { planned: 0, checked: 3, reused: 0, deferred: 0, failed: 0, ...units },
  candidates: { pending: 1, rejected: 0, confirmed: 2, refuted: 1, inconclusive: 0, gone: 0 },
  gaps: [{ repository: 'orders-api', kind: 'unsupported', reason: 'No parser for this language.', files: 4, examples: ['a.py'] }],
  context: { received: 0, missing: 1 },
});

export const link = (changes: Partial<LinkView> = {}): LinkView => ({
  consumer: 'web', provider: 'api', type: 'http', contract: 'GET /orders', origin: 'declared', strength: 'strong', version: 'notVersioned',
  consumerVersion: null, providerVersion: null, consumerCommit: commit, providerCommit: commit, consumerPlaces: [], providerPlaces: [], note: null, compatibility: 'notCompared', comparisons: [], ...changes,
});

export const finding = (changes: Partial<FindingDetails['finding']> = {}): FindingDetails => ({
  finding: {
    id: 'finding-1', repositories: ['orders-api', 'orders-web'], rule: 'contract.response-nullability', title: 'A field can be null', severity: 'high', confidence: 'high', status: 'open',
    firstObservedAt: at, lastObservedAt: at, lastVerifiedAt: at, expiresAt: null, version: 7, reproduced: null, assumptions: null, ...changes,
  },
  statement: {
    rootCause: '<img src=x onerror=alert(1)>', expected: 'e', observed: 'o', trigger: 't', impact: 'i', assumptions: ['The route is public.'], counterEvidence: [], recommendedVerification: 'Call it.', check: 'c',
    places: [], artifact: 'c'.repeat(64),
    test: { outcome: 'reproduced', reason: 'The test of the defect fails, the control passes.', artifact: 'd'.repeat(64) },
  },
  history: [{ version: 1, at, actor: 'auditmesh', status: 'open', reason: 'Confirmed.', runId: 'run-1', expiresAt: null }],
});

const anchor = (repository: string, startLine: number, endLine: number) => ({ repository, commit, path: 'src/a.cs', symbol: null, startLine, endLine, sha256: 'd'.repeat(64) });

export const evidence: EvidenceFile = {
  schemaVersion: 1,
  rule: 'contract.response-nullability',
  places: [
    { anchor: anchor('orders-api', 8, 9), role: 'statement', excerpt: 'first\nsecond' },
    { anchor: anchor('orders-web', 4, 4), role: 'statement', excerpt: 'use' },
    { anchor: anchor('orders-api', 8, 9), role: 'evidence', excerpt: 'first\nsecond' },
    { anchor: anchor('orders-web', 20, 20), role: 'contradiction', excerpt: 'guard' },
  ],
};

export const workspace: WorkspaceView = {
  id: 'shop', provider: 'fake', agents: [{ provider: 'fake', model: null }, { provider: 'codex', model: null }], groups: [], schedules: [],
  repositories: ['orders-api', 'orders-web'].map((id) => ({ id, branch: 'main', profiles: [], tags: [] })),
};

const units = { planned: 0, checked: 8, reused: 2, deferred: 1, failed: 1 };

export const overview = (changes: Partial<OverviewView> = {}): OverviewView => ({
  since: at,
  runs: [{ status: 'blocked', count: 1 }, { status: 'partial', count: 2 }],
  findings: [{ status: 'open', severity: 'high', count: 3 }, { status: 'regressed', severity: 'high', count: 1 }, { status: 'falsePositive', severity: 'high', count: 5 }],
  changes: { new: 2, resolved: 0, regressed: 1 },
  repositories: { total: 3, complete: 1, incomplete: 1, unknown: 1 },
  units,
  lastComplete: run(),
  usage: { calls: 7, callsWithoutUsage: 7, inputTokens: null, outputTokens: null },
  ...changes,
});

export const repositories: RepositoryState[] = [
  {
    id: 'orders-api', branch: 'main', profiles: [], tags: [], coverage: 'incomplete', openFindings: 4, lastComplete: null, linksRunId: 'run-0',
    later: { runId: 'run-2', status: 'cancelled', finishedAt: at },
    last: { runId: 'run-1', mode: 'full', status: 'partial', finishedAt: at, commit, units, filesNotAnalyzed: 6 },
  },
  { id: 'orders-web', branch: 'main', profiles: [], tags: [], coverage: 'unknown', openFindings: 0, lastComplete: null, last: null },
];

export const trends = (changes: Partial<TrendsView> = {}): TrendsView => ({
  compared: ['orders-api'],
  previous: { from: '2026-01-05T09:00:00Z', to: '2026-02-04T09:00:00Z', open: 5, new: 2, resolved: 0, regressed: 0 },
  current: { from: '2026-02-04T09:00:00Z', to: '2026-03-06T09:00:00Z', open: 3, new: 1, resolved: 3, refuted: 1, regressed: 0 },
  repositories: [{ repository: 'orders-api', previous: 'complete', current: 'complete' }, { repository: 'orders-web', previous: 'partial', current: 'stale' }],
  points: [
    { at: '2026-01-05T09:00:00Z', open: 0, severe: 0, fresh: 0, stale: 0, unknown: 2 },
    { at: '2026-02-04T09:00:00Z', open: 5, severe: 1, fresh: 1, stale: 0, unknown: 1 },
    { at: '2026-03-06T09:00:00Z', open: 7, severe: 2, fresh: 1, stale: 1, unknown: 0 },
  ],
  ...changes,
});

export const comparison = (changes: Partial<RunComparison> = {}): RunComparison => ({
  base: run({ id: 'run-0' }), run: run(), repositories: [{ repository: 'orders-api', baseCommit: commit, commit: null }], onlyInBase: ['orders-web'], onlyInRun: [],
  baseUnits: units, units, baseOpen: 4, open: 3,
  findings: [{ finding: finding().finding, before: null, after: 'open' }, { finding: finding({ id: 'finding-2', title: 'Another one' }).finding, before: 'open', after: 'resolved' }],
  remaining: { count: 0, first: [] },
  links: { added: [link()], removed: [link({ contract: 'GET /old' })], changed: [{ before: link({ contract: 'Orders', type: 'nuget', consumerVersion: '1.0.0' }), after: link({ contract: 'Orders', type: 'nuget', consumerVersion: '2.0.0' }) }], same: 9, notCompared: 2 },
  ...changes,
});
