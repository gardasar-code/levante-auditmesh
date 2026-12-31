[Русский](integrations.ru.md) | **English**

# Integrations: what works and where it ends

Everything here is off until the [settings](settings.md) name it. No integration can make a finding: only the verifier
does, from the source of the audited commit.

**No integration has been tried against a real external service.** The tests use local stand-ins that follow the public
documentation. Before you rely on one, try it with a test project of your own.

## Data that comes in

| Integration | What it does | Where it ends |
|---|---|---|
| [Webhooks](webhooks.md) of GitHub and GitLab | A signed push or a proposed change starts an audit of exactly the reported commit | Results for a proposed change are only in the report. Contracts with other repositories are not checked for it. Forks and drafts are ignored by default |
| [Results of static analysis](alerts.md), SARIF 2.1.0 | Alerts of approved tools are a hint for the agent; the verifier never sees them | AuditMesh runs no such tool. Results without a line, and links between repositories, get no alerts |
| [Facts of compilers](analysis.md) | Structure of C#, TypeScript and JavaScript for the agent | Types of packages are unknown. No facts about state for TypeScript. Other languages are a gap |
| [Contracts](graph.md) | HTTP, gRPC, Kafka and packages are linked; OpenAPI 3, AsyncAPI 2 and 3, JSON Schema, Avro and Protobuf are compared | A registry of schemas is not read. OpenAPI 2, references to other files and gRPC in TypeScript are not supported |
| [External context](context.md) | An agent asks an approved MCP server, read only, through the gateway | Every tool is approved by hand and by the hash of its description. A server that needs OAuth is not supported |

## Data that goes out

| Integration | What leaves | What it needs | Where it ends |
|---|---|---|---|
| [SARIF](api.md) of a report | A file that you download. No source lines, no people | The right to read | Nothing is uploaded |
| [Issues](publishing.md) in GitHub and GitLab | Exactly the approved text | A target that is switched on, and an administrator who approves each plan | A public project is refused unless you allow it. GitHub needs the token of a user account. There is no MCP tool for publishing |
| [Messages](webhooks.md) | Numbers, states and ids | An allowed receiver and a secret for the signature | One format, signed as in Standard Webhooks. There is no adapter for a messenger or e-mail |
| [MCP server](mcp.md) | What the token may read | A token or OAuth | Tasks, subscriptions, sampling and roots are not offered. Only the official C# SDK and plain requests were tried as clients |

## What none of them can do

- Change the code, a branch or a pull request.
- Write anything outside without the approval of a person. Messages are the exception: they are sent as soon as the
  settings name a receiver.
- Confirm, refute or close a finding because an external system says so.
- Choose another repository, agent, policy or budget than the settings.

## When something is missing

A missing or refused source never makes an audit look better. The report names files without facts, alerts that are out
of date, and contracts that were not compared or not understood. Every refused upload and every failed delivery has a
reason, and the alert `delivery_failed` of the [monitoring](monitoring.md) shows what did not arrive.
