export const en = {
  app: { name: 'Levante.AuditMesh', skip: 'Go to the content', workspace: 'Workspace', overview: 'Overview', repositories: 'Repositories', runs: 'Audits', findings: 'Findings', schedules: 'Schedules', system: 'System', signOut: 'Sign out', language: 'Language', menu: 'Sections' },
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
    title: 'It did not work', stale: 'What you see below is from {{time}}.', offline: 'The portal gives no answer. Check the connection.', gone: 'The file was removed when its retention ended.', notFound: 'There is no such object, or you have no access to it.',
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
    reports: 'Reports', reportMarkdown: 'Download Markdown', reportJson: 'Download JSON', reportSarif: 'Download SARIF',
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
  schedules: {
    title: 'Schedules', help: 'Schedules of the settings file are changed in the file. They can be paused here, and the pause stays after a restart.', empty: 'There are no schedules, or you do not see the whole workspace.', create: 'Create a schedule', createTitle: 'New schedule', editTitle: 'Change the schedule {{id}}',
    name: 'Name', nameHelp: 'Lowercase letters, digits and hyphens. It cannot be changed later.', state: 'State', when: 'When', next: 'Next audit', what: 'What', last: 'Last audit', never: 'Not yet', actions: 'Actions', origins: { settings: 'from the settings file', operator: 'created by an operator' },
    pause: 'Pause', pauseOf: 'Pause {{id}}', resume: 'Continue', resumeOf: 'Continue {{id}}', edit: 'Change', editOf: 'Change {{id}}', delete: 'Delete', deleteOf: 'Delete {{id}}', deleteTitle: 'Delete the schedule {{id}}?', deleteText: 'The audits it has started stay.',
    everything: 'the whole workspace', group: 'group {{id}}', chosen: 'chosen repositories', day: 'Day', time: 'Time', timeZone: 'Time zone', save: 'Save', cron: 'Quartz expression', cronHelp: 'Seconds, minutes, hours, day of the month, month, day of the week. For example: 0 30 2 1 * ?', cronWrong: 'This is not a Quartz expression.',
    frequencies: { daily: 'Every day', weekdays: 'Monday to Friday', weekly: 'Once a week', custom: 'Own expression' }, plans: { daily: 'Every day at {{time}}', weekdays: 'Monday to Friday at {{time}}', weekly: '{{day}} at {{time}}' },
    preview: 'The next audits', yourTime: 'Your time: {{time}}', noTime: 'Enter a time.', zoneWrong: 'The server does not know this time zone.', tooOften: 'Audits have to be at least 15 minutes apart.', noMoment: 'There is no such moment in the future.',
  },
  system: { title: 'System', sections: 'Parts of the system', tabs: { agents: 'Agents', connections: 'External sources', state: 'State', trail: 'Commands', access: 'Access' } },
  agents: {
    help: 'The agents belong to the installation, so all workspaces share the limits. A day begins at midnight UTC.', state: 'State', pause: 'Paused', retryAt: 'The next try is at {{time}}.', retryNext: 'The next call tries again.', version: 'Version', updating: 'Being installed', previous: 'Version before', policy: 'Updates',
    concurrent: 'Calls at the same time', callsToday: 'Calls today', callsPerDay: 'Calls in a day, at most', tokensToday: 'Counted tokens today', tokensPerDay: 'Counted tokens in a day, at most', reported: 'Reported tokens today',
    incomplete: 'Some calls have no report about tokens. They count with an estimate and may have cost money. There are no prices here: only the account of the provider shows them.',
    events: 'Versions of {{agent}}', at: 'When', event: 'Event', detail: 'Detail', kinds: { measured: 'Found', activated: 'In use', failed: 'Not accepted', rolledBack: 'Returned', interrupted: 'Interrupted' },
    update: 'Update', updateOf: 'Update {{agent}}', updateText: 'The executor downloads the version, checks its signature and tries it without a paid call. Running audits keep their version.', wanted: 'Version', wantedHelp: 'Empty: the newest compatible one.', accepted: 'The executor has the request. The result appears in the list of versions.',
    rollback: 'Return', rollbackOf: 'Return {{agent}} to the version before', rollbackText: 'Audits use the version {{version}} again, also those that began with the present one.', refused: 'The executor refused.',
    failures: {
      unavailable: 'The provider does not answer.', notIsolated: 'The agent could not be isolated.', busy: 'The agent is busy.', noExecutor: 'The executor does not answer.', authentication: 'The provider does not accept the credential.', quota: 'The quota of the account is used up.', rateLimit: 'The provider asks to wait.',
      refusal: 'The provider refused the question.', timeout: 'The agent did not finish in time.', malformed: 'The answers cannot be read.', cancelled: 'The call was stopped.',
    },
  },
  connections: {
    help: 'MCP servers that audits may ask. What is approved is written in the settings file and reviewed there. Here a server can only be stopped.', empty: 'The settings of this workspace name no external server.', state: 'State', address: 'Address', credential: 'Credential', credentialYes: 'is set', credentialNo: 'is not set', limit: 'Questions in one audit, at most',
    calls: 'Questions in 30 days', callCounts: 'answered: {{received}}, denied: {{denied}}, no answer: {{unavailable}}, skipped: {{skipped}}', lastCall: 'Last question', approved: 'Approved', suspend: 'Stop', suspendOf: 'Stop {{id}}', resume: 'Allow again', resumeOf: 'Allow again {{id}}', probe: 'Check', probeOf: 'Check {{id}}',
    noAnswer: 'There is no usable answer.', answered: 'The server answered at {{time}}.', offered: 'What {{id}} offers', capability: 'Name', kind: 'Kind', tool: 'tool', resource: 'resource', approval: 'Approval', description: 'Text of the server',
    approve: 'To approve something, read its description, put these lines into the settings file, delete what is not needed and fill in the arguments.', snippet: 'Lines for the settings file',
  },
  state: {
    alerts: 'Needs attention', alert: {
      schemaWrong: 'The database does not fit this version.',
      schedulerLate: 'A planned moment has passed and nothing was started. Check that the Host runs with its scheduler.',
      queueStopped: 'Work has been waiting for more than five minutes, and nobody does it. Check the log of the Host.',
      queueSlow: 'The first step has been waiting for more than two hours. There is more work than the workers can do.',
      runsBlocked: 'An audit needs an operator. Its page says why.',
      agentPaused: 'Calls of an agent are held back. The tab “Agents” says why.',
      serverFailing: 'An external source has not answered in the last day. The tab “External sources” shows which one.',
      lowSpace: 'Less than 2 GB is free where the evidence files are.',
      retentionLate: 'Expired files are not being removed. Check the log of the Host.',
    },
    at: 'State at {{time}}', queue: 'Queue', waiting: 'Waiting steps', oldest: 'The first one waits since', later: 'Steps with a later start', running: 'Running steps', lost: 'Steps without a worker', lostHelp: 'A worker does not answer. Another one takes its steps.', blocked: 'Audits that need an operator', deferred: 'Audits that wait and continue by themselves',
    scheduler: 'Scheduler', triggers: 'Active schedules', next: 'Next audit', storage: 'Files', artifacts: 'Evidence files and reports', size: 'Size', free: 'Free space', database: 'Database', migration: 'Last migration', migrations: 'Migrations',
    backup: 'The portal does not know whether there is a backup. Check it where the backups are made.',
  },
  trail: {
    help: 'Every command and every refused attempt, with the name of the access. Commands that failed for another reason are not here.', outcome: 'Result', channel: 'Channel', channels: { rest: 'Portal or REST', mcp: 'MCP', internal: 'The system' }, actor: 'Who', command: 'Command', subject: 'Object', at: 'When', empty: 'No command fits these filters.',
  },
  access: {
    principals: 'Who has access', help: 'Access is given and taken away in the settings of the installation. Tokens and their hashes are never shown.', name: 'Name', kind: 'Signs in with', kinds: { token: 'Token', oAuth: 'OAuth' }, role: 'Role', where: 'Where', expires: 'Expires', never: 'Never', tools: 'Writing tools of MCP',
    mcp: 'The MCP server of this installation', path: 'Path', writes: 'Writing tools', writesOn: 'allowed for those who have them in the list', writesOff: 'off for everybody', rate: 'Requests in a minute', size: 'Largest answer', authority: 'Authorization server',
  },
  status: {
    schedule: { active: 'Active', paused: 'Paused', off: 'Off' },
    agent: { ready: 'Works', paused: 'Paused', unavailable: 'Does not work', off: 'Not enabled' },
    connection: { enabled: 'Allowed', disabled: 'Off in the settings', suspended: 'Stopped' },
    approval: { none: 'Not approved', approved: 'Approved', changed: 'Changed since the approval', missing: 'Not offered any more', writes: 'Can change something: not possible' },
    outcome: { accepted: 'Accepted', denied: 'Denied' },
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
