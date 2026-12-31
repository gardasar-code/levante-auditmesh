# ADR-022. Delivery: three images, secrets in files, one service with the engine

**Status:** Accepted for implementation, 2026-12-31. Implements [ADR-010](adr-010-aspire-and-compose.md), answers the open question of
[ADR-015](adr-015-executor.md).

## Context

An operator without a .NET SDK has to install, update and restore AuditMesh. The executor needs the socket of the container engine, and
the Host has to reach it from a container. Until now it listened on the loopback interface only.

## Options

For the executor:

- **A service of the machine, outside Compose.** The smallest change, but the operator needs .NET, and a container reaches the loopback
  interface of its machine only with tricks.
- **The network of the machine for Host and executor.** Loopback works again, but the Host then sees every local service.
- **A container in a network with the Host only.** Chosen.

For secrets: variables are the simplest, but everybody who may inspect a container reads them, and they get into diagnostic output. Files
are mounted one by one. Chosen.

## Decision

1. **Three images from one Dockerfile:** host, executor, portal. The migration is the Host with another command. Base images are pinned by
   digest. Processes are not root, the file system is read-only, there are no capabilities.
2. **The executor joins only the network `jobs`, together with the Host.** It listens outside loopback only when
   `Executor:AllowNonLoopback` says so. It still asks for the token. It is off by default (profile `executor`) and the only service with the socket.
3. **The executor asks the engine for the digest of its own image.** The gateway and the check of the isolation cannot differ from the
   version that runs.
4. **Secrets are files:** password of the database, key of the sessions, token of the executor, credentials. The directory is closed to other
   users of the machine. A missing or empty file stops the start.
5. **Structured settings are files too** (`Configuration:File`): access, recipes. The file wins over variables.
6. **PostgreSQL is a profile.** Without it the same file works with a database elsewhere. The network of the built-in database has no way out.
7. **A missing image is an error.** Compose would otherwise look for the name in a public registry, where it can belong to somebody else.
8. **A backup is a dump of the database and then the files of evidence.** A file is written before the row that names it, so the installation can
   go on working. There are no downgrades of the schema: the way back is the backup made before the upgrade.
9. **Architectures are stated by where the tests ran,** not by what the base images offer.

## Consequences

- Source code and answers travel between Host and executor without encryption, inside one machine. An executor on another machine needs
  TLS first.
- Whoever takes over the Host can use the recipes of the executor, not the engine.
- Packages of the distribution inside the images are not pinned, so two builds can differ. Attestations come with #36.

## Revisit when

Images are published (#36), or more than one worker is needed (#47).
