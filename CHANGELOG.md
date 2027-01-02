[Русский](CHANGELOG.ru.md) | **English**

# Changelog

All notable changes to Levante.AuditMesh are recorded in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project will follow [Semantic
Versioning](https://semver.org/). Rules for keeping the changelog are in [CONTRIBUTING.md](CONTRIBUTING.md#changelog).

## [Unreleased]

### Added

- **Local topology:** Aspire starts PostgreSQL, Host and portal with health checks and shared traces; an MCP endpoint at `/mcp` (#5).
- **Access:** tokens stored as hashes, roles, workspace and repository scopes, the same for the API and MCP (#6).
- **Database:** schema for runs, queue and findings, a separate migration step, readiness checks the schema version (#8).
- **Settings:** a strict YAML file with repositories, groups, dependencies and schedules, and the command `validate` (#9).
- **Queue and schedules:** durable queue with leases, retries, cancel, pause and resume; one run for one planned moment (#11).
- **Sources:** read-only snapshots of local and remote git repositories with fixed commits and a baseline for incremental runs (#10).
- **Planning:** inventory without running code, versioned profiles for C# and TypeScript, bounded units, a reason for everything that is not checked (#12).
- **Agents:** provider contract, versioned prompts, strict answers with places checked in the snapshot, a fake provider without a model (#13).
- **Evidence:** an independent check of every candidate, evidence files addressed by their content (#15).
- **Findings:** one finding for one defect across runs, closed and reopened only with evidence, decisions of people with history (#16).
- **Links:** a graph of packages and routes between repositories, version comparison, contract defects confirmed from both sides (#14).
- **API and reports:** REST with paging, idempotent commands and an OpenAPI document; a JSON and a Markdown report of every run with hashes of the evidence (#17).
- **MCP server:** read-only tools, resources and prompts over the same queries and rights as REST, with bounded answers (#18).
- **External context:** questions about contracts to approved MCP servers, pinned by a digest; a missing answer makes a run partial (#20).
- **Portal:** starting and following audits, coverage, links, evidence from both sides and decisions, in English and Russian (#19).
- **Demo:** one command starts a complete audit of synthetic repositories without a model or an account (#21).
- **Executor:** a separate process that runs named recipes in disposable containers with limits, cancel and cleanup after a crash (#22).
- **Codex:** an adapter for Codex CLI 0.180.0 without tools; failures of the account, the quota and the provider are told apart (#23).
- **Claude Code:** an adapter for Claude Code 2.1.358 with the same rules (#24).
- **Regression tests:** an agent can write a test for a confirmed defect, which runs without a network and is kept as evidence; off by default (#25).
- **Budgets:** agents per profile and for the check, limits per run and provider that parallel calls cannot pass, a pause for all calls after a refusal (#26).
- **Versions of agents:** the executor can install newer versions from signed packages after a rehearsal without a model, keeps the version of a run and can go back; off by default (#27).
- **Audits with real agents:** Codex and Claude Code can analyze and check once the installation enables them; a run survives a stop of the provider, the executor or the Host without duplicates (#28).
- **Portal, operations:** steps with their attempts, the budget, a choice of the agent, filters of audits, search and order of findings, the age of the state when the connection is lost (#29).
- **Portal, overview:** numbers of a workspace that lead to the same lists, the state of every repository, filters and evidence of links, and what a change can reach (#31).
- **MCP for clients that act:** four tools that change something, off by default and granted one by one to a token; sign-in through an authorization server; a limit of requests; access is taken back without a restart; a finding can be checked again from MCP, the API and the portal (#30).
- **Portal, management:** schedules with a preview of the next moments, versions and use of agents, external servers that can be stopped at once, the state of the system, the audit trail and who has access (#32).
- **Installation:** Docker Compose with images of your own build, secrets in files, a built-in or an external PostgreSQL, scripts for the first start, backup and restore; an [upgrade and the way back](docs/operations/deployment.md) are tested (#33).
- **[Monitoring](docs/operations/monitoring.md):** one trace for every audit, metrics, nine alerts in the portal, the API, the log and as a metric; expired evidence is removed (#34).
- **Evaluation:** a tool that measures precision, recall, repeated claims and coverage of audits on synthetic repositories with known answers; real agents only by name and within a token limit (#35).
- **Dry run of a release:** images with their digests, SBOM, a scan for known vulnerabilities and an installation from exactly these files; [nothing is published yet](docs/operations/releases.md) (#36).
- **Pilot:** a [guide](docs/operations/pilot.md) and an automatic run of the whole way with synthetic code; an honest list of [what is not proven](docs/roadmap/mvp-readiness.md) (#37).
- **Publishing:** a report in SARIF 2.1.0, a [plan of issues](docs/operations/publishing.md) that calls nobody, and an outbox that writes an approved issue once even when the answer is lost (#38).
- **Portal, trends:** two equal periods and two audits compared over the repositories checked in both, groups and pages for large graphs, every call of an agent, saved filters, reports that say when they expire (#39).
- **MCP, people and clients:** calls that wait for the approval of a person in the portal, completion of ids, a bridge for clients that start a program, a tested table of protocol revisions (#40).
- **Facts of compilers:** agents see who calls a member and which state it changes, for C# at once and for TypeScript in a sandbox; nothing of a repository is built or run, and missing facts are named (#41).
- **Webhooks and messages:** a new commit or a proposed change on [GitHub or GitLab](docs/operations/webhooks.md) starts an audit of exactly this commit; short signed messages tell the result without texts about defects (#42).
- **Issues in GitHub and GitLab:** [approved texts](docs/operations/publishing.md) become issues of a private project, once and with labels; a page in the portal for plans, approvals and deliveries; the state in the tracker is shown and never changes a finding (#43).
- **Results of static analysis tools:** a pipeline uploads [SARIF](docs/operations/alerts.md) of an approved tool, and agents get the alerts about unchanged files as hints; a finding still needs evidence and an independent check, and refused uploads stay visible (#44).
- **Changes of contracts:** AuditMesh finds gRPC services and Kafka topics in the code and [compares descriptions](docs/operations/graph.md) in OpenAPI, AsyncAPI, Avro, JSON Schema and Protobuf with the earlier commit and with the copy of the consumer; what cannot be decided is named and never counts as compatible (#45).
- **Limits of the integrations:** one page says [what each integration does and where it ends](docs/operations/integrations.md), another [what is proven for them](docs/roadmap/p1-readiness.md). None was tried against a real service yet (#46).
- **Several processes:** [workers](docs/operations/scaling.md) take work next to the Host, with common limits, fair turns between workspaces and at most 100 waiting audits for each. A process with another schema, other files or a wrong clock takes nothing (#47).
- **Model servers:** the provider `modelserver` asks a [server of your own](docs/operations/agents.md#model-server) with the Chat Completions API, so the source code can stay in your network. Every provider now says what it cannot do (#48).
- **Repairs:** an agent can write a small change for a finding, and its regression test checks it in the sandbox. An administrator can [publish it](docs/operations/repairs.md) as a new branch with a draft request. It is off by default, and nothing is merged automatically (#49).
- **Context for ordinary files:** besides schemas, an audit can ask approved servers about [documents of the team and an index of the code](docs/operations/context.md#kinds-of-sources). Such an approval names the version, the license, the repositories and its last day. Two servers can no longer share a credential: such settings are refused (#50).
- **P2 checked as a whole:** [what is proven and what is not](docs/roadmap/p2-readiness.md). A repair whose publication failed half way can be withdrawn completely, its approval also covers the branch the request goes to, and characters that nobody can see are refused. Upgrades from releases of P0 and P1 are tested with their own files (#51).
- **OpenCode:** the provider `opencode` asks [your own models](docs/operations/agents.md#opencode) through OpenCode 1.19.6, also those that think before they answer. The gateway lets it ask once per job, so no repeated call escapes the budget (#107).
- **Excluded files:** Markdown files that the settings exclude were still sent to the agent as documentation. They no longer are (#107).
- **Size of questions:** code in other languages and generic types is sent as it is, and units are cut to what the model can read. Before, an audit of AuditMesh itself with a context of 65536 tokens could check nothing (#107).
- **Model server:** an answer is limited to 16000 tokens by default. Before, a model that repeated itself kept the server busy for 15 minutes (#107).
- **List of providers:** all are asked at once. Before, an executor that hung delayed the page by 5 seconds for each of them. A local model pointed at it in the audit of this repository (#107).
- **Out of memory:** a job killed for its memory is always reported so. Before, Docker could miss the reason, and the output of killed tests counted as their result (#117).
- **Commands of the Host:** a mistyped command or `validate` without a file is explained. Before, it started the whole server (#107).
- **Reasons first:** an agent notes what it looked at before it concludes, and the notes are stored with the task. Before, a real model that was held to the schema answered "nothing found" at once (#107).
- **Code outside of declarations:** a defect in the top-level statements of a C# program, for example in the routes of a small API, can be reported. Before, every one of them was refused (#107).
- **One defect, one finding:** every profile leaves to the others what they look for. Before, a real model reported the same defect under up to three profiles (#107).
- **Check of a finding:** the checking agent also sees where the used types are declared and who calls the quoted code. An audit of this repository reported a path in a name that its type does not allow (#107).
- **Mistakes in the settings:** the line of an unknown name with a hyphen or a space is right. Before, the line of the section around it was given. A local model found this through OpenCode in the audit of this repository (#107).
- **Control characters in answers** are removed. Before, a single U+0000 from a model made the database refuse the whole answer, and the question was paid for again (#107).
- **Doubt stays doubt:** the checking agent no longer confirms a defect whose condition depends on code it was not shown. An audit of this repository confirmed a crash on an empty list that is never empty (#107).
- **Results are not lost:** code seen by a stopped run, or with a statement nobody checked, counts as not audited; a known finding is checked again after every change of its code; known findings beyond the limit are [named](docs/operations/findings.md) and make the audit partial. A short failure of the database no longer throws away the answer of an agent (#110).
- **Instructions:** agents are told every requirement their answer is checked for. Before, a real model lost all defects it had found because it left `counterEvidence` empty. All files are checked again once (#107).
- **Portal, results:** an audit says first how much was checked, groups what was not by reason and shows [every statement](docs/operations/portal.md#reading-the-screens) with the answer of the check, also in REST and MCP. Findings can be limited to one audit. The sections moved to the side, and waiting approvals are counted on every page (#109).
- **Blocked audits:** an operator can [finish one with the answers it has](docs/operations/portal.md#starting-an-audit) in the portal and by REST. Before, the only other way was to throw them away (#111).
- **Waiting audits:** the portal, REST and `get_run` say how far every stage is and what an audit waits for: another audit of the same repository, a moment or a free worker (#112).
- **Copies of repositories:** System → State shows their size and the free space of every process, the alert `low_space` looks at them too, and a copy nobody used for [30 days](docs/operations/monitoring.md#mirrors-of-repositories) is removed (#113).
- **One file:** the tab "Coverage", REST and `list_units` say whether an audit checked a file, found by a part of its path (#124).
- **Comparison through MCP:** the tool `compare_runs` says what changed between two audits. A finding that was not checked again no longer looks repaired (#125). Findings that stayed open are named there, in the portal and in the report (#129).
- **Trust in findings:** the portal, REST and MCP say whether a test reproduced a defect or only agents read the code, and that [confidence](docs/operations/findings.md) is not a probability (#133).
- **Code that was not checked:** the reason names the [limit](docs/operations/settings.md) that was reached, and the portal and MCP say that the next audit begins with the rest (#134).
- **Portal for the keyboard and small screens:** the focus is always visible and follows to a new page, rows of a table become cards on a phone, a wrong form leads to its first wrong field, an unknown address has its own page (#136).
- **Nothing gets lost in the portal:** a decision of somebody else no longer removes what was written, a link opens after the sign-in, an accepted risk can be extended and shows its end, and stopping an external source asks first (#137).
- **Refuted is not repaired:** a resolved finding says whether its code changed, was removed or is the same as when it was confirmed; the trends count the last ones apart. A check that could not decide is shown at the finding with what it lacked (#138).
- **What needs a person:** the overview begins with blocked audits, waiting requests, agents that do not work and alerts of the installation. Operators read the [state](docs/operations/monitoring.md#alerts) too, which keeps alerts for 30 days, and the start of an audit says that an agent is not ready (#139).
- **Nothing hidden:** the portal shows settings, [messages](docs/operations/webhooks.md) to other systems and uploaded results of tools, the code of undecided statements, and numbers for logs and traces. Evidence and repairs can be downloaded, and the list of commands says what was decided, links to it and has a filter by days (#140).
- **Reasons:** an action that is not possible says why and who can do it, reasons of the API are shown in Russian too, and evidence shows the code around the marked lines (#141).
- **What was checked:** an audit says what it looked for, what other audits checked with the same content and when no agent was called. "Check the rest" starts an audit of what is left, reports name assumptions, counter-evidence and undecided statements, and a comparison begins with the audit before (#142).
- **Decisions:** a person can agree with a finding, and the list and the overview show those nobody has decided about. A plan of issues can be dropped and a repair withdrawn with a reason, a sent issue has its link, and a request of a program has a number and leads to its result (#146).
- **Schedules:** the form names the agent and warns that source code leaves the installation, the list says which moments were missed and why, every next moment has the clock of the reader too, and operators see what is left of the limits of an agent (#147).
- **Honest numbers:** a stopped or failed audit no longer hides what the one before it checked, the search for a file names another audit that checked the same content, the impact of a change lists consumers that first need an upgrade, and the Markdown report counts contracts without a known consumer and names the configured model (#151).
- **What happened:** a decision is named (defect confirmed, opened again), a finding leads to the audit that confirmed it last, approvals, decisions and dropped plans end with a message, a plan that waits is not made twice, and the overview says when nothing waits (#152).
- **Small remarks:** the dialogs explain the modes of an audit, a stopped audit names who stopped it, and the list of findings names the file and the line (#155).
- **Questions and answers of agents:** an installation can keep them for 1 to 30 days for its administrators, without values that look like credentials. Off by default (#156).
- **Nothing is overlooked:** the overview also names repairs that wait, decisions that end soon and incomplete audits, a repair that cannot be allowed says why, its changed lines look different, and a refused request of a program can have a reason (#158).
- **Only what can be done:** a repair waits only while it can really be allowed, and otherwise the page names what is in the way; the overview shows stuck audits and agents only to those who can act, and MCP lists decisions that end soon (#161).

### Security

- **Local mode:** the Host refuses to listen outside the loopback interface and to start with an unknown setting (#6).
- **Git:** isolated configuration without hooks and helpers, allowlists of directories and servers, no redirects (#10).
- **Agents:** source text is sent only as data, without values that look like credentials (#13).
- **Portal:** the access token stays in an encrypted cookie that scripts cannot read; strict content security policy (#19).
- **Sandbox:** no network except a gateway to one provider that keeps the credential; jobs are refused until the isolation is measured (#22).

### Documentation

- **Project:** goals and current state, contribution and security policy, roadmap (#1).
- **Architecture:** overview, trust boundaries and decisions on platform, storage, agents, access and evidence (#2).
- **Security:** threat model with the state of every measure, access guide (#6).

### Build

- **Solution:** .NET 11, locked dependencies, warnings as errors, version from the git tag (#3).

### CI and infrastructure

- **Checks of every pull request:** build, format, tests, secret scan, dependency review and CodeQL, without secrets (#4).
