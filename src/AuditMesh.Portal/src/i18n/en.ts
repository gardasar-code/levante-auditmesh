export const en = {
  app: { name: 'Levante.AuditMesh', skip: 'Go to the content', workspace: 'Workspace', overview: 'Overview', repositories: 'Repositories', runs: 'Audits', findings: 'Findings', signOut: 'Sign out', language: 'Language', menu: 'Sections' },
  signIn: {
    title: 'Sign in', token: 'Access token', help: 'The operator of this installation gives it to you.', submit: 'Sign in', busy: 'Signing in…',
    refused: 'The token is not accepted. Check that it is complete and has not expired.', unavailable: 'The API is not available. Try again later.',
    apiVersion: 'API version: {{version}}', apiDown: 'The API is not available.', required: 'Enter the token.',
  },
  common: {
    loading: 'Loading…', retry: 'Try again', cancel: 'Cancel', close: 'Close', none: 'None', unknown: 'unknown', copy: 'Copy', copied: 'Copied', next: 'Next page', first: 'First page', all: 'All',
    line: 'line {{line}}', lines: 'lines {{from}}–{{to}}',
  },
  error: {
    title: 'It did not work', stale: 'What you see below is from {{time}}.', offline: 'The portal gives no answer. Check the connection.', notFound: 'There is no such object, or you have no access to it.',
    forbidden: 'Your role does not allow this.', conflict: 'Somebody changed it in the meantime. Read the new state and decide again.', other: 'The request failed (code {{status}}).',
  },
  workspaces: { title: 'Workspaces', empty: 'No workspace is available to you. Ask the operator for access.', repositories_one: '{{count}} repository', repositories_other: '{{count}} repositories' },
  overview: {
    title: 'Overview', period: 'Period', periods: { 7: '7 days', 30: '30 days', 90: '90 days', 365: '365 days' },
    complete: 'Repositories whose last audit checked everything planned: {{done}} of {{total}}.', gaps: 'The numbers say nothing about what was not checked.', noProof: 'This does not mean that the code has no defects.', showRepositories: 'Show the repositories',
    open: 'Open findings', changes: 'Changes since {{time}}', new: 'New', resolved: 'Resolved', regressed: 'Returned', decided: 'Findings with a decision', runs: 'Audits', noRuns: 'There was no audit in this period.',
    lastComplete: 'Last complete audit: {{time}}', neverComplete: 'No audit has checked everything planned yet.', units: 'Coverage', unitsHelp: 'Units of work in the last audit of every repository.', withResult: 'With a result', usage: 'Calls of the agents in the period',
  },
  repositories: {
    title: 'Repositories', help: 'The list belongs to the settings of the workspace. An audit of the links alone does not count here.', empty: 'No repository fits this filter.', coverage: 'State', last: 'Last audit', lastOf: 'Last audit of {{repository}}: {{time}}', files: 'Files not analyzed',
    findings: 'Open findings', findingsOf: 'Open findings of {{repository}}: {{count}}', links: 'Links', linksOf: 'Show the links of {{repository}}', show: 'Show', audit: 'Audit', start: 'Start', startOf: 'Start an audit of {{repository}}',
  },
  filter: { since: 'Created since {{time}}', newSince: 'New since {{time}}', changedSince: 'Changed since {{time}}' },
  runs: {
    title: 'Audits', empty: 'There are no audits yet.', emptyFilter: 'No audit fits these filters.', agent: 'Agent', leaves: 'Parts of the source code are sent to the agent {{provider}}, and its calls can cost money.', start: 'Start an audit', startTitle: 'Start an audit', startHelp: 'The audit looks at the last commit of each branch. The source is not changed.',
    mode: 'Mode', repositories: 'Repositories', repositoriesRequired: 'Choose at least one repository.', submit: 'Start', busy: 'Starting…', status: 'Status', created: 'Created', by: 'Started by', schedule: 'schedule {{id}}', open: 'Audit of {{time}}',
  },
  run: {
    title: 'Audit', cancel: 'Stop the audit', cancelTitle: 'Stop the audit?', cancelText: 'Work that is already done stays. The audit cannot be continued.', confirmCancel: 'Stop', cancelling: 'Stopping…', cancelRequested: 'The audit stops after the current steps.',
    resume: 'Continue', keep: 'Keep running', finished: 'Finished', notStarted: 'not yet', started: 'Started', elapsed: 'Duration', tabs: { overview: 'Overview', work: 'Steps', coverage: 'Coverage', graph: 'Links', usage: 'Usage' }, sections: 'Parts of the audit',
    progress: 'Progress', stageCount: '{{done}} of {{total}}', stageFailed: '{{count}} failed', stageWaiting: 'not started', commits: 'Commits', repository: 'Repository', branch: 'Branch', commit: 'Commit', compared: 'Compared with',
    results: 'Results', confirmed: 'Confirmed statements', undecided: 'Undecided', waiting: 'Not checked yet', refuted: 'Refuted', rejected: 'Without real evidence', showFindings: 'Show the findings of the workspace',
    reports: 'Reports', reportMarkdown: 'Download Markdown', reportJson: 'Download JSON',
  },
  runMessage: {
    queued: 'The audit waits for its turn.', running: 'The audit is running. The results are not complete yet.', deferred: 'The audit waits and continues by itself.', blocked: 'The audit needs an operator.',
    partial: 'The audit is finished, but not everything was checked.', succeeded: 'Everything planned was checked. This does not mean that the code has no defects.', failed: 'The audit failed. There is no result.', cancelled: 'The audit was stopped. The results are not complete.',
  },
  work: {
    title: 'Steps', empty: 'No step fits this filter.', stage: 'Stage', task: 'Part', next: 'Next attempt', attempts: 'Attempts', open: 'Show', show: 'Show attempts: {{task}}', started: 'Started', duration: 'Duration', noEnd: 'No end recorded',
    notStarted: 'It was not tried yet.', newest: 'Only the last {{count}} are shown.',
  },
  coverage: {
    units: 'Units of work', checked: 'Checked', reused: 'Unchanged since an earlier check', planned: 'Not finished', deferred: 'Deferred', failed: 'Failed', gaps: 'Files that were not analyzed', noGaps: 'Every file was a part of the analysis.',
    reason: 'Reason', files: 'Files', kind: 'Kind', examples: 'Examples', open: 'Units without a result', noOpen: 'Every planned unit has a result.', unit: 'Unit', context: 'External sources', source: 'Source', question: 'Question', result: 'Result', more: 'Only the first {{count}} are shown.',
  },
  graph: {
    title: 'Links between repositories', empty: 'No links were found between the repositories of this audit.', pending: 'The links are known after the planning.', picture: 'Picture of the links. The table below has the same data.', consumer: 'Consumer', provider: 'Provider', contract: 'Contract', state: 'State', versions: 'Versions', note: 'Note',
    type: 'Type', direction: 'Direction', both: 'Both', uses: 'What it uses', usedBy: 'Who uses it', shown: '{{shown}} of {{total}} links', evidence: 'Evidence', show: 'Show', showLink: 'Show {{contract}}, {{consumer}}', origin: 'Known from', origins: { declared: 'the settings', static: 'the source code', declaredAndStatic: 'the settings and the source code' },
    version: 'Version', places: 'Places', noPlaces: 'No line in the source is known.', impact: 'What a change can reach', impactHelp: 'Repositories that use the changed one, also through others. It is a hint where to look and not a defect. A link that is not known can hide more.', changed: 'Changed repository', choose: 'Choose…', noImpact: 'No known consumer in this audit.', distance: 'Distance, 1 is direct',
    outside: 'outside of the audit', cycles: 'Repositories that depend on each other', tooLarge: 'There are too many repositories for a picture. Use the table.',
  },
  usage: {
    budget: 'Budget of the audit', budgetHelp: 'The audit ends as partial when a limit is reached. Calls without a report count with their estimate. There are no prices.', agent: 'Agent', share: '{{used}} of {{limit}}', counted: 'Counted tokens',
    title: 'Calls of the agents', help: 'Only what the providers reported. The estimate is an upper bound for the limits and not usage.', provider: 'Provider', model: 'Model', stage: 'Stage', calls: 'Calls', failed: 'Failed', input: 'Input tokens', output: 'Output tokens', withoutUsage: 'Calls without numbers', estimate: 'Estimate for them', empty: 'No agent was called.',
  },
  findings: {
    title: 'Findings', text: 'Title or rule', search: 'Search', sort: 'Order', sorts: { newest: 'The newest first', severity: 'The most severe first' }, empty: 'There are no findings with these filters. It says nothing about code that was not checked.', status: 'Status', severity: 'Severity', repository: 'Repository', finding: 'Finding', repositories: 'Repositories', verified: 'Last checked', active: 'Open and returned',
  },
  finding: {
    rule: 'Rule', confidence: 'Confidence', firstSeen: 'First seen', lastChecked: 'Last checked', expires: 'Valid until', cause: 'Cause', expected: 'Expected', observed: 'Observed', trigger: 'What triggers it', impact: 'Impact', check: 'Independent check', assumptions: 'Assumptions', counter: 'What speaks against it',
    recommended: 'How to check it', evidence: 'Evidence', evidenceHelp: 'The lines as they were at the checked commit. Credentials are removed.', evidenceMissing: 'The evidence file is not available any more.', symbol: 'Symbol',
    test: 'Regression test', testFile: 'Download the test and its result',
    testOutcomes: { reproduced: 'Shows the defect', notReproduced: 'Did not show the defect', inconclusive: 'No result' },
    history: 'History', run: 'audit', runOf: 'Audit of version {{version}}', version: 'Version {{version}}', system: 'by {{actor}}',
    places: { statement: 'named by the analysis', evidence: 'read again by the independent check', contradiction: 'speaks against it' },
  },
  triage: {
    title: 'Decision', help: 'It is recorded with your name and does not change the code.', status: 'Decision', reason: 'Reason', reasonHelp: 'Write what the next reader has to know.', reasonRequired: 'Enter a reason.', until: 'Valid until', untilHelp: 'After this day the finding is open again.', submit: 'Save the decision', busy: 'Saving…', saved: 'The decision is saved.', choose: 'Choose a decision.',
    options: { acceptedRisk: 'Accept the risk', falsePositive: 'Not a defect', suppressed: 'Hide', open: 'Open again' },
  },
  recheck: {
    title: 'Check again', help: 'Starts a full audit of {{repositories}}. It looks at this finding again and uses the budget of an ordinary audit.', submit: 'Start the audit', busy: 'Starting…',
  },
  status: {
    run: { queued: 'Queued', running: 'Running', deferred: 'Deferred', blocked: 'Blocked', partial: 'Partial', succeeded: 'Succeeded', failed: 'Failed', cancelled: 'Stopped' },
    finding: { open: 'Open', resolved: 'Resolved', regressed: 'Returned', acceptedRisk: 'Risk accepted', falsePositive: 'Not a defect', suppressed: 'Hidden' },
    coverage: { unknown: 'No audit to see', incomplete: 'Not complete', complete: 'Everything planned was checked' },
    context: { received: 'Received', unavailable: 'Unavailable', denied: 'Denied', skipped: 'Skipped' },
    task: { pending: 'Waits', leased: 'Running', completed: 'Done', blocked: 'Blocked', failed: 'Failed', cancelled: 'Stopped' },
    unit: { planned: 'Not finished', checked: 'Checked', reused: 'Unchanged', deferred: 'Deferred', failed: 'Failed' },
    gap: { excluded: 'Excluded', unsupported: 'Not supported', deferred: 'Deferred' },
  },
  severity: { info: 'Info', low: 'Low', medium: 'Medium', high: 'High', critical: 'Critical' },
  confidence: { low: 'Low', medium: 'Medium', high: 'High' },
  mode: { full: 'Full', incremental: 'Changes only', crossRepository: 'Links between repositories' },
  role: { viewer: 'Viewer', reviewer: 'Reviewer', operator: 'Operator', admin: 'Administrator' },
  stage: { acquire: 'Reading the sources', plan: 'Planning', analyze: 'Analysis', verify: 'Independent check', reconcile: 'Comparing with known findings', report: 'Report' },
  contract: { nuget: 'NuGet package', msbuildSdk: 'MSBuild SDK', npm: 'npm package', http: 'HTTP', grpc: 'gRPC', kafka: 'Kafka', configuration: 'Configuration' },
  link: { current: 'Current', consumerOlder: 'Older package', weak: 'Only the route fits', unknown: 'Not known' },
};

type Shape<T> = { [K in keyof T]: T[K] extends string ? string : Shape<T[K]> };
export type Dictionary = Shape<typeof en>;
