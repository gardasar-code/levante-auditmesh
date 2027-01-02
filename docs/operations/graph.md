[Русский](graph.ru.md) | **English**

# Links between repositories

A run that covers several repositories first builds a graph: who uses whose packages, routes, services and topics. All repositories are fixed at one commit
each, and every link names both commits. Nothing from the repositories is executed.

| Kind | Provider | Consumer |
|---|---|---|
| `nuget`, `msbuildSdk` | Project with `PackageId` or `IsPackable` | `PackageReference`, central versions, `global.json`, the SDK of a project |
| `npm` | `name` in `package.json` | Dependencies; the version from `package-lock.json` when there is one |
| `http` | Minimal API, controllers, OpenAPI documents | `fetch` and clients such as `axios` in TypeScript |
| `grpc` | A class that extends `Service.ServiceBase` in C#, `.proto` files | `Service.ServiceClient` in C# |
| `kafka` | `Produce` of Confluent.Kafka, `producer.send` of KafkaJS, AsyncAPI documents | `Subscribe` and `consumer.subscribe`, AsyncAPI documents |
| `configuration` | Only from `relationships` | Only from `relationships` |

The name of a topic has to be written as a text or as a constant. When it comes from a configuration, the link shows the expression in braces and
the other side stays unknown. A description that a consumer holds is a copy and not an offer.

## What is known about a link

| Value | Meaning |
|---|---|
| Strength `strong` | One provider of the package or of the service with its full name, or a route or a topic together with an entry in `relationships` |
| Strength `weak` | Only the route, the topic or the short name of the service fits. Another one can have the same |
| Strength `unknown` | A side is missing, or several repositories fit. The link says what would settle it |
| Version `same` | The consumer uses the source that is in the run |
| Version `consumerOlder` | The consumer is pinned to an older package. A change reaches it only after an upgrade, so it is **not** a defect today. For events it is different: an older schema does not stop them. "What a change can reach" lists such a consumer as `afterUpgrade` |
| Version `consumerNewer`, `unknown` | Cannot be compared with this source |

A contract that nobody uses in the run is listed too, with the remark that other consumers can exist.

## What has changed

AuditMesh compares descriptions of the same contract: the one of the provider with the earlier commit of an incremental audit, and with the copy
in the repository of the consumer. No model takes part, and both commits, files and content ids are recorded.

| Description | Files |
|---|---|
| OpenAPI 3 | `*openapi*` and `*swagger*`, or everything in `openapi/`, as JSON or YAML |
| AsyncAPI 2 and 3 | `*asyncapi*`, or everything in `asyncapi/`, as JSON or YAML |
| Protobuf | `*.proto`, services with all messages they use |
| Schema of a topic | `<topic>-value.avsc` or `.json`. With a version `<topic>-value.v3.avsc`, then the highest one counts |

| Result | Meaning |
|---|---|
| `unchanged` | No difference |
| `compatible` | A consumer that follows the old description goes on working |
| `breaking` | It can stop working: a field of an answer is gone or can be null, a request needs more, a type or a number is another one |
| `unknown` | It depends on the consumer, for example a new value of an enumeration, or a part cannot be compared. The part is named |
| `notCompared` | There are no two descriptions. This says nothing about the change |

A result is a fact about two files and not a finding. Whether the consumer uses the changed part is checked by an agent, and a finding still needs
places in both repositories. The report lists everything `breaking` and `unknown`. A full audit has no earlier commit, so it compares only with
the copy of the consumer.

## What is analyzed

The profile `contracts` looks at strong links. For a package its version has to be the current one too. The agent gets files of both sides, and a
defect counts only with a real place **in both repositories**. The other links are only shown. To have a route or a topic checked, name it:

```yaml
relationships:
  - provider: orders-api
    consumer: orders-web
    type: http
    contract: orders
```

The mode `crossRepository` checks only links. The other modes check them together with the rest.

## Limits

- Values that depend on a condition in a project file stay unknown. Floating versions too.
- Prefixes of route groups, routes in constants and HTTP clients in C# are not read yet. gRPC in TypeScript is not either.
- Only registered layouts are known as schemas of topics. Avro and JSON files with other names are not linked to a topic.
- OpenAPI 2, references to other files, anchors in YAML, Protobuf extensions and schemas of Avro inside of AsyncAPI are not supported. They appear as
  `unknown` or as a gap in the coverage, never as compatible.
- Headers of answers and the address of a server are not compared.
- A finding about a link is closed by a check of both sides. When the call itself is removed, a person has to close it.
- A link with a repository the caller cannot see is not shown and changes no other answer.
