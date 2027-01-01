[Русский](executor.ru.md) | **English**

# Executor

The executor runs agents and analyzed code in disposable containers. It is a separate process, because access to a container engine is
close to full access to the machine. **There is no other way to run them**: when the executor cannot isolate a job, it refuses it.

Recipes for agents are in [Agents](agents.md), recipes for tests in [Regression tests](tests.md). An audit uses the
executor for both.

## Requirements

- Docker Engine 28 or newer on Linux with cgroup version 2, or Docker Desktop or OrbStack on macOS.
- A dedicated machine or a rootless engine for code you do not trust. A container shares the kernel with the machine.

## Start

In an installation with Compose: [Sandboxes](deployment.md#sandboxes). By hand:

```bash
dotnet publish src/AuditMesh.Executor -c Release -t:PublishContainer
docker image inspect levante-auditmesh-executor --format '{{.Id}}'   # the value for Executor__Image
dotnet src/AuditMesh.Executor/bin/Release/net11.0/Levante.AuditMesh.Executor.dll --urls http://127.0.0.1:5390
```

`/health/ready` answers 200 when the isolation is measured. The reason for another answer is in the log.

## Settings

An unknown key stops the start.

| Variable | Default | Meaning |
|---|---|---|
| `Executor__TokenSha256` | required | SHA-256 of the token of the Host |
| `Executor__Image` | its own image in a container, otherwise required | Image of the executor by digest. The gateway and the check of the isolation use it |
| `Executor__AllowNonLoopback` | `false` | Listen on other interfaces too. Only for a network where nobody but the Host is: the connection is not encrypted |
| `Executor__Installation` | `auditmesh` | Marks everything the executor creates. **Two executors on one engine need different names**: each removes what it does not know |
| `Executor__DockerSocket` | `/var/run/docker.sock` | Local socket of the engine |
| `Executor__Runtime` | default of the engine | A stronger runtime, for example `runsc` |
| `Executor__MaxJobs` | 2 | Jobs at the same time |
| `Executor__MaxInputMb` | 64 | Files of one job |
| `Executor__StateDirectory` | none | Needed for [versions of agents](agents.md#versions). When it is lost, the images of the settings are used |

## Recipes

A caller names a recipe and sends files. Everything else is written by you, under `Executor__Recipes__<name>__`:

| Key | Default | Meaning |
|---|---|---|
| `Api` | none | `ChatCompletions`: the executor itself asks a [model server](agents.md#model-server). Then `Image` and `Command` are not needed, and `Environment` has only its `ANSWER_TOKENS` and `ANSWER_TOKENS_FIELD` |
| `Image` | required | By digest. Pull it yourself: a job downloads nothing. An image with `VOLUME` is refused |
| `Command__0`, `__1`… | required | Program and arguments, without a shell |
| `Environment__<NAME>` | none | `{gateway}` is the address of the provider for the sandbox, `{token}` a key for this job only |
| `MemoryMb`, `Cpus`, `Processes` | 2048, 1, 256 | Without swap |
| `ScratchMb` | 256 | `/tmp`, the only writable directory. It is in memory and counts as memory |
| `OutputMb`, `TimeoutSeconds` | 16, 900 | The job is stopped when it passes them |
| `Provider__Url` | no network | `https://` and the host |
| `Provider__Paths__0` | required | Exact paths that can be called with POST |
| `Provider__CredentialFile` | required | File with the credential. It never gets into the sandbox |
| `Provider__Header`, `Provider__Prefix` | `Authorization`, `Bearer ` | How the provider wants it |
| `Provider__Private` | `false` | The service is in your network: a private address and http are allowed |
| `Provider__SingleCall` | `false` | One call for one job, and a failure in a form the program does not repeat. Required for [OpenCode](agents.md#opencode) |

The files of the job are in `/input`, read-only.

## When something goes wrong

| Sign | Reason |
|---|---|
| "The isolation does not work" | The text names what is open. Usually the engine or the machine has no limits for containers |
| "The image of the recipe is not on the machine" | Pull it by its digest |
| "The credential of the recipe is missing" | The file is absent, empty or not readable |
| "All places are taken" | `MaxJobs` jobs are running |

After a crash everything that is left is removed at the next start. Until then a running sandbox goes on within its limits. To look at it:
`docker ps --filter label=auditmesh.installation=auditmesh`.
