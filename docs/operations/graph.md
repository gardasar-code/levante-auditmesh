[Русский](graph.ru.md) | **English**

# Links between repositories

A run that covers several repositories first builds a graph: who uses whose packages and routes. All repositories are fixed at one commit
each, and every link names both commits. Nothing from the repositories is executed.

| Kind | Provider | Consumer |
|---|---|---|
| `nuget`, `msbuildSdk` | Project with `PackageId` or `IsPackable` | `PackageReference`, central versions, `global.json`, the SDK of a project |
| `npm` | `name` in `package.json` | Dependencies; the version from `package-lock.json` when there is one |
| `http` | Minimal API, controllers, OpenAPI documents | `fetch` and clients such as `axios` in TypeScript |
| `grpc`, `kafka`, `configuration` | Only from `relationships` | Only from `relationships` |

## What is known about a link

| Value | Meaning |
|---|---|
| Strength `strong` | One provider of the package, or a route together with an entry in `relationships` |
| Strength `weak` | Only the route fits. Another service can have the same one |
| Strength `unknown` | A side is missing, or several repositories fit. The link says what would settle it |
| Version `same` | The consumer uses the source that is in the run |
| Version `consumerOlder` | The consumer is pinned to an older package. A change reaches it only after an upgrade, so it is **not** a defect today |
| Version `consumerNewer`, `unknown` | Cannot be compared with this source |

A contract that nobody uses in the run is listed too, with the remark that other consumers can exist.

## What is analyzed

The profile `contracts` looks at strong links whose version is current or that have no version. The agent gets files of both sides, and a
defect counts only with a real place **in both repositories**. The other links are only shown. To have a route checked, name it:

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
- Prefixes of route groups, routes in constants and clients in C# are not read yet.
- A finding about a link is closed by a check of both sides. When the call itself is removed, a person has to close it.
- A link with a repository the caller cannot see is not shown and changes no other answer.
