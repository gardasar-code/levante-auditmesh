# Product mind map

What a person can do or learn with AuditMesh, and where the code says so. The map is a tool for choosing the next task: a leaf that is
only partly there, or missing, is in the table under the picture. Decisions are in the [ADRs](../adr/README.md), the structure in the
[overview](overview.md).

Read from the code on 2027-01-02, with #161. Whoever adds, closes or drops a leaf changes the map in the same pull request.

Marks: no mark is "there", `~` is "partly", `x` is "missing", `adr` is "left out on purpose".

```mermaid
mindmap
  AuditMesh
    Audit
      Start
        By a person in the portal
        By a schedule
        By a git webhook
        By an MCP client
      Follow
        Steps and attempts
        What it waits for
        Blocked - continue, finish, stop
        ~ Blocked audit of an MCP client
      Coverage
        Units with and without result
        Was a file checked
        Check the rest
      Usage
        Calls and tokens, no prices adr 017
        Questions and answers, off by default adr 039
    Findings
      Evidence
        Lines at the checked commit
        Statements - confirmed, refuted, undecided
      Decision
        Agree, accept, false positive, hide
        Reason and expected version
        ~ End of an accepted risk
      Identity
        Fingerprint and aliases
        x Merge two findings
      Recheck is a full audit adr 020
    Outcomes
      Reports JSON Markdown SARIF
      Comparison of two audits
      Issues in a tracker
        Plan, approve exact texts, deliveries
      Repairs
        Ask, test twice, approve hash, branch
        Why one cannot be allowed
        Never merged adr 036
      Messages to other systems
        ~ Four events only
    Workspace view
      Overview
        What needs a person now
        Complete audits first
      Repositories
        x One repository through REST
      Trends
        Same repositories in both periods
        ~ Course before the first complete audit
        Nothing by person adr 027
      Links between repositories
        Graph, impact, contract changes
    Programs
      REST with OpenAPI
      MCP read
        Fewer objects and filters than REST
      MCP write
        Grant for each tool adr 020
        Approval in the portal adr 028
        Refusal with a reason
        No repairs through MCP adr 036
      Static analysis uploads
      External context adr 014 and 037
    Operations
      Schedules
        File or operator, one owner adr 021
        Missed moments
      Agents
        Versions, limits, pause
        Consent to real agents adr 019
      State and alerts
      Audit trail
        Commands only, reading is a known gap
      Access
        Changed in the settings only adr 021
    Data and boundaries
      Retention
        Evidence and reports 180 days
        ~ Rows without an end
        Questions and answers 0 to 30 days adr 039
      Trust
        Repository text is data
        Sandbox of the executor adr 015
        One authorization for all doors adr 008
```

## Leaves that are not simply there

| Leaf | State | Place | What is missing |
|---|---|---|---|
| Blocked audit of an MCP client | Partly | `src/AuditMesh.Host/Mcp/WriteTools.cs:66`, `src/AuditMesh.Host/Api/AuditEndpoints.cs:116-123` | REST has `/resume` and `/finish`. MCP has only `cancel_audit`, which throws the answers away. A client that started an audit cannot keep what is there. ADR-020 names four tools, so a fifth needs a new decision |
| One repository through REST | Missing | `src/AuditMesh.Host/Mcp/AuditTools.cs:64`, `src/AuditMesh.Host/Api/AuditEndpoints.cs:61` | MCP has `get_repository`, REST only the list. The portal has no page of one repository |
| End of an accepted risk | Partly | `src/AuditMesh.Application/Findings/ReconcileHandler.cs:172-181` | A decision that has ended is opened again only when the next audit reconciles. The overview names it seven days before and until then; no message is sent |
| Merge two findings | Missing | `docs/adr/adr-011-evidence-identity-retention.md:36-37` | ADR-011 answers duplicates with "a person can merge findings". There is no such command in REST, MCP or the portal. Not verified: whether aliases can be written by anything but a rename |
| Four events only | Partly | `src/AuditMesh.Domain/Publishing/Notification.cs:3-15` | Finished, stuck, approval waiting, delivery stuck. No message for a repair or a plan that waits for an administrator, or for a missed moment of a schedule. Not verified on a running installation |
| Course before the first complete audit | Partly | `src/AuditMesh.Portal/src/components/overview/TrendChart.tsx:13-14` | A point without a complete audit draws nothing. When every point is like that, the picture has axes and no word why |
| Rows without an end | Partly | `docs/operations/monitoring.md:75`, `src/AuditMesh.Persistence.Postgres/AuditMeshDbContext.cs:32-102` | Statements of agents and uploads quote source code and are never removed. The guide says so; an end for them needs a decision, because findings and comparisons read the statements |
| Audit trail | On purpose | `docs/security/threat-model.md:132-133` | Reading, and a command that was allowed and then failed, are not recorded. Named as a known gap, not a leaf to close without a new reason |
| Access | On purpose | `docs/adr/adr-021-management-in-the-portal.md:30` | Tokens and roles are changed in the settings file only |

## Not verified

- Whether messages and missed moments of schedules behave on an installation as the code reads.
- Whether the portal is complete against every parameter of the API; only the operations were compared (`src/AuditMesh.Portal/src/lib/generated/api.ts` against the components). Every operation except the upload of tool results is used, and that one belongs to a CI.
- Sizes: how many rows the unnamed tables gain in a month.
- Questions and answers (ADR-039) were read in the code and in `tests/Tests.Integration/Api/ExchangeTests.cs`, not on a running installation.
