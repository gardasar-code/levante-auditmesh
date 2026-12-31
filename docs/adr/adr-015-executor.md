# ADR-015. The executor: named recipes, measured isolation, a gateway that keeps the credential

Status: accepted, [#22](https://github.com/gardasar-code/levante-auditmesh/issues/22). 31 December 2026. Implements
[ADR-007](adr-007-execution-sandbox.md), extends [ADR-013](adr-013-infrastructure-project.md).

## Context

ADR-007 asks for a small broker between the Host and the container engine. Open were: how files get into a sandbox, how an agent calls
its provider without being able to take the credential or send code to somebody else, and how the broker knows that the isolation works.

## Alternatives

- **Mount a directory of the machine.** Simple, but a path becomes a part of the protocol, and a mistake opens the machine.
- **A proxy with CONNECT and a list of hosts.** The agent needs the credential itself. With an own account at the same provider hostile
  code could also store the source there: the host is allowed.
- **Trust the settings of the container.** An engine that ignores an option does not always say so.

## Decision

1. `AuditMesh.Executor` is a separate process and the only one with the socket of the engine. It references `AuditMesh.Sandbox`, which
   holds what it shares with the Host, and knows nothing about audits.
2. The operator describes recipes: image by digest, command, limits, provider. A caller sends the name of a recipe and files. Unknown
   settings stop the start.
3. Files travel as an archive. The executor builds a new one from it: only plain files with relative paths, readable, limited. They go
   into a volume that the sandbox gets read-only. No directory of the machine is ever mounted.
4. A sandbox without a provider has no network. With one it has an internal network with a single neighbor, the gateway: a container per
   job, made from the image of the executor. It accepts a key that is valid for this job, forwards POST to listed paths of one provider and
   puts the real credential in place of the key. The resolved address is checked, redirects are refused.
5. Before the first job, every ten minutes and after a change of the engine the executor starts a container made like a sandbox and looks
   from inside: user, capabilities, system call filter, limits, mounts, routes. Until this succeeds every job is refused.
6. A job lives as long as its request. The end of the request, the time limit and a stop of the executor remove it. Everything has labels,
   and at the start and every minute whatever belongs to no known job is removed.
7. The engine keeps no output of a sandbox. The executor passes it on and does not log it.

## Consequences

- The agent must accept another address for its provider. Codex and Claude Code have to prove it in #23 and #24.
- Images are pulled by the operator: a job never downloads one.
- Docker 28 or newer with cgroup version 2 is required.
- Every job costs up to two containers, a network and a volume, about a second.
- The executor listens on the loopback interface only. How the containers of an installation reach it is decided in #33.

## Revisit when

A provider cannot be used through the gateway, inputs outgrow the memory of the executor, or the executor moves to another machine.
