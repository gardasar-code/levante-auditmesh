[Русский](portal.ru.md) | **English**

# Portal

A web page for starting audits, following them, reading the evidence and recording decisions. It shows what the
[API](api.md) returns and has no rules of its own.

## Signing in

A person enters an [access token](access.md). The portal checks it with the API and keeps it encrypted in a cookie that no script can
read, for eight hours. The page itself never gets the token or the address of the API. A token that was taken back stops working at the
next request.

| Role | Sees | Can do |
|---|---|---|
| Viewer | Everything in the granted workspaces | Nothing else |
| Reviewer | The same | Decide on findings, plan issues |
| Operator | The same | Also start, stop and continue audits, keep schedules |
| Admin | Also state, commands, external sources and access under "System" | Also approve issues, change versions of agents, check and stop external sources |

A hidden button is only a convenience: the API checks the rights.

## Overview and repositories

The overview counts findings, audits, coverage and calls of a workspace. Every number leads to the list with the same filter, and the list
has exactly as many items. A person with rights for some repositories gets numbers about those only.

- The first message says for how many repositories the last audit checked everything planned. Without that, an empty list of findings proves
  nothing.
- **Repositories** shows the last audit of each one, its commit, units with a result and files that were not analyzed. "No audit to see"
  can also mean that an audit exists that includes a repository hidden from you.
- When nothing waits for you, the page says so. When a part could not be asked, it says that instead.
- "Needs attention" comes first and holds only what you can act on: stuck audits, requests of programs, plans, repairs you can allow, accepted
  risks and hidden findings that end within seven days, and repositories whose last audit left something out. Each line leads to the place where it is done.
- "Nobody has decided yet" counts open findings without a decision of a person, and leads to them.
- An audit that was stopped or failed changes nothing about what the one before it checked. It is named next to that one.
- Links are known only from an audit of several repositories, so "Show" leads to the last one of those.
- An audit of the links alone does not make a repository look checked.
- Repositories are added and removed in the [settings](settings.md), not here.

## Approvals

Programs with [such a token](mcp.md#with-the-approval-of-a-person) ask here before they change something. Read the request, then approve or refuse
it. The page looks for new requests every 15 seconds. An approval covers one request, once, within 15 minutes. The number tells requests with the
same content apart, and a used one leads to what it has made. A refusal can have a reason: the program reads it, and it stays with the request.

## Publications

Findings become [issues in a tracker](publishing.md). A reviewer makes a plan, an administrator reads every text and sends exactly these. The page
then shows what arrived, with links to the issues, and why something did not. "Do not send" drops a plan with a reason. The overview tells
administrators how many plans wait. A finding names the plan that waits for it and offers no second one.

## Trends

Two periods of equal length are compared, the last one and the one before it.

- The numbers are about repositories with a **complete audit in both periods**. The message says how many those are. If there are none, nothing
  is compared: a repository that was added or not checked would look like a change of the code.
- **State of the repositories** keeps apart what was checked completely, only in part, earlier than the period, and never.
- **Open findings over both periods** covers all repositories you see. The line is dashed while one of them had never been checked completely.
  The table under it has the same numbers.
- Nothing is counted by person. The numbers say nothing about the work of anybody.

## Starting an audit

Choose the repositories, the mode (each says what it reads) and the agent if the workspace offers [more than one](agents.md). A warning says when
source code leaves the installation. An agent that is not enabled leaves the audit blocked: "Continue" tries it again, "Finish with what
is there" keeps the results so far and leaves the rest to the next audit of the changes, "Stop the audit" throws them away and keeps the name of who did it. Two clicks or a repeated request start one audit.

## Reading the screens

- The top of an audit says how many of the planned units of code were checked. Read this number before the findings: about the rest the audit
  says nothing.
- **Check the rest** starts an audit of changes for the same repositories. It skips everything an earlier audit has checked with the same content,
  so several audits cover together what one cannot. "Repositories" counts them together too.
- "No agent was called" means that nothing has changed since an earlier check. Its results still hold, but nobody has read the code again.
- **Partial** means that something planned has no result. The tab "Coverage" groups it by reason and can list the single units. It also names
  files that were not analyzed ("Was a file checked?" finds one of them by a part of its path, and names another audit that checked the same content), external sources that did not answer and what was used of [other tools](alerts.md).
- **Succeeded** means that everything planned was checked, not that the code has no defects.
- **Statements** shows everything agents claimed and what the independent check said. Only confirmed statements become findings. An
  **undecided** one can still be a defect: its reason and what is missing help a person who knows the code to decide. "Show the code" opens the lines the check has looked at.
- A waiting audit says at the top what it waits for: another audit of the same repository, a moment or a free process.
- **Steps** lists the work of the audit: what waits and until when, every attempt and why it failed.
- **Budget** in "Usage" shows how many calls and tokens of the limit are used. There are no prices.
- **Unknown** tokens in "Usage" are not zero: the provider did not report them.
- **Evidence** shows the lines as they were at the checked commit, marked among those around them. The others prove nothing. A contract defect has a place on both sides.
- **Links** can be filtered by repository, direction, type, state and [change of the contract](graph.md#what-has-changed). "Show" names the commit and the lines of both sides and what differs in the descriptions. "What a change
  can reach" lists consumers, also indirect ones: a hint where to look, not a defect.
- **Large graphs** have no picture. Choose a **group** of connected repositories or one repository. Long tables have pages, and every button
  works with the keyboard.
- The code of a finding and a proposed repair can be downloaded, the repair as a `.patch` file for `git apply`.
- **For the logs** in the overview of an audit has its number and the number of its [trace](monitoring.md#traces). An error of the server shows its own.
- **Each call** in "Usage" names the step, the agent, the prompt, the time and why a call failed. When the installation
  [keeps them](monitoring.md#questions-and-answers-of-agents), an administrator can open the question and the answer there.
- An action that is not possible now says why, and who can do it.
- **Comparison** shows an earlier audit next to this one, without a choice the one right before it: only repositories of both, findings whose state changed, findings that stayed open, and links that were added,
  removed or changed. It can be downloaded as Markdown, by people who see all repositories of both audits.
- **Reports** are files with a [retention](monitoring.md). When they are gone, the page says so; numbers and comparisons stay.
- Texts of a finding are written by an agent. They are shown as plain text, with names of the code in another font, and are not translated.
- The page asks for the state every two seconds while an audit runs. When the connection is lost, it keeps the last state, says from when it
  is, and goes on by itself.
- A decision made for an old state is refused. The page then shows the new state.

The sections are on the left, on a narrow screen behind the button "Sections". Requests that wait for your decision are counted next to
"Approvals" on every page.

Findings can be searched by title and rule, sorted by severity and limited to those confirmed by one audit. Filters and tabs are a part of the address, so a link opens the same view for a colleague with access.
A filter of findings or audits can be saved under a name. It stays in this browser, up to 20 for each list.

## Schedules

The page lists what starts audits: the next moment with the clock of the schedule, the last audit, and who owns it.

- Schedules of the [settings file](settings.md#schedules) are changed in the file. Here they can only be paused.
- An operator can create others: every day, Monday to Friday, once a week, or with an own Quartz expression. The dialog shows the next five
  moments before saving, also in your time. Audits of such a schedule are at least 15 minutes apart.
- **Paused** is a decision of a person and stays after a restart. **Off** means that the settings switched it off or that a repository of it
  is gone.
- Deleting a schedule keeps its audits.

## System

| Tab | Shows |
|---|---|
| Agents | For everybody. Whether each agent works, why it is paused, its version and limits. Operators and administrators also see today's use, administrators update and return a version |
| Settings | For everybody. What the next audit works with: profiles, excluded files and limits of every repository, agents, retention, messages and webhooks. Without addresses and names of credentials |
| Messages | For everybody with the whole workspace. Every [message](webhooks.md) to another system, whether it arrived and why not |
| Results of tools | For everybody. [Uploaded files](alerts.md), what is used of them and why one was refused |
| External sources | [MCP servers](context.md) of the workspace. "Check" compares what a server offers with what is approved and prepares the lines for the settings file. "Stop" asks first and then works at once, in running audits too |
| State | Queue, scheduler, files and database in numbers. **A step without a worker** is taken over by another worker. What needed a person in the last 30 days stays in the list with its begin and end. Also for operators |
| Commands | Who did what, what was decided and what was refused, with a link to the object and a filter by days, for the workspaces you administer as a whole |
| Access | Names, roles, scopes and [MCP](mcp.md) tools of every access, without tokens and hashes |

The tabs without another note are for administrators. What needs a person now is also at the top of the overview. Numbers that are not known are called unknown: calls without a report may have cost money,
and the portal cannot tell whether there is a [backup](database.md).

## Settings

| Variable | Meaning |
|---|---|
| `AUDITMESH_API_URL` | Address of the Host. Required |
| `PORTAL_SESSION_KEY` | 32 random bytes in base64: `openssl rand -base64 32`. Without it every restart signs everybody out, and several copies of the portal do not understand each other |
| `PORTAL_SESSION_KEY_FILE` | A file with this key instead of the variable |
| `PORT`, `HOSTNAME` | Where the portal listens |

The cookie is marked `Secure` when the request came over https; a proxy in front has to set `X-Forwarded-Proto`. Without https use the
portal only on the same computer.

## Development

`dotnet run --project src/AuditMesh.AppHost` starts everything with three synthetic repositories in the workspace `demo`. The tokens
`access-token` (administrator) and `viewer-token` are parameters in the dashboard. An external source of context is synthetic too. The agent is a [fake](settings.md): it calls no model
and knows only a few patterns.
