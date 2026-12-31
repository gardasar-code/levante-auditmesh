[Русский](deployment.ru.md) | **English**

# Installation

Docker is enough: neither .NET nor Node.js is needed. Images are not published yet, so you build them yourself.

| Processor | State |
|---|---|
| linux/amd64 | Tested by CI in every pull request |
| linux/arm64 | Tested by hand in a Linux machine on macOS (OrbStack) |
| Others | Not supported |

You need Docker Engine 28 with Compose 2.24 or newer, `openssl` and `bash`.

## First start

```bash
git clone https://github.com/gardasar-code/levante-auditmesh.git && cd levante-auditmesh
deploy/build.sh 0.1.0            # some minutes
cd deploy
./init.sh 0.1.0                  # settings, secrets and the first access token
```

`init.sh` shows the token of the administrator **once**. Then:

1. Put your repositories, or links to them made with `mount --bind`, into `sources/`, or name another directory in `.env` as
   `AUDITMESH_SOURCES`. They are mounted read-only. Symbolic links to the outside do not work in a container.
2. Describe them in `config/auditmesh.yaml`, see [Settings](settings.md). The path of a repository begins with `/sources/`.
3. Start and wait until everything is ready:

   ```bash
   docker compose run --rm --no-deps host validate /config/auditmesh.yaml
   docker compose up --detach --wait
   ```

The portal is at <http://localhost:3000>, the API and MCP at <http://localhost:5380>. Until you change the settings, the agent is `fake`:
nothing leaves the machine and nothing is paid for.

## What is where

| Path in `deploy/` | Content |
|---|---|
| `.env` | Version, addresses, the parts that run. [All variables](../../deploy/example.env) |
| `config/auditmesh.yaml` | [What is audited](settings.md). A change needs `docker compose restart host` |
| `config/host.json` | [Access](access.md), [agents](agents.md#enable-an-agent), limits: everything the other pages write as `Section__Key` |
| `config/executor.json` | [Recipes](executor.md#recipes) |
| `secrets/` | Password of the database, key of the sessions, token of the executor |
| `secrets/sources/`, `secrets/context/`, `secrets/agents/`, `secrets/integrations/` | Your credentials for git, external sources, models and [webhooks](webhooks.md), one file each |

Keep `secrets/` closed for other users (`chmod 700`), and the files inside readable (`chmod 644`): the containers run as other users.
If the sources are closed for others, set `AUDITMESH_SOURCES_GROUP` to the number of a group that may read them.

## Open it to others

Both ports are open to this machine only, and there is no encryption. For other people put a proxy with TLS in front. It has to pass
the host name and `X-Forwarded-Proto`. Name the address of the API in `AUDITMESH_API_HOSTS`.

## Sandboxes

Real agents and tests need the [executor](executor.md). It has the socket of Docker, and that is **close to full access to the machine**:
use a machine for AuditMesh alone.

`./init.sh 0.1.0 --executor` prepares it. In an existing installation:

1. Add `executor` to `COMPOSE_PROFILES` and set `AUDITMESH_DOCKER_GROUP` to the result of `stat -c %g /var/run/docker.sock`.
2. Add `"Sandbox": { "Url": "http://executor:8080" }` to `config/host.json`.
3. `docker compose up --detach --wait`. It succeeds only when the isolation was measured.

The credential of an agent is `secrets/agents/<name>`, in the recipe `/run/credentials/agents/<name>`. The image of the executor does not have to be
named, it finds its own.

## A database of your own

PostgreSQL 18. Remove `database` from `COMPOSE_PROFILES`, set `AUDITMESH_DATABASE_HOST` and the variables next to it, and put
the password into `secrets/database-password`. The user has to be the owner of the database. For a connection over a network use
`SSL Mode=VerifyFull`.

## Backup

```bash
./backup.sh /safe/place
```

The command prints the directory of the backup: the database and the files of evidence. The installation goes on working meanwhile. The backup
holds excerpts of your source code. **Settings and `secrets/` are not in it**: keep them separately. Mirrors of repositories are not in it either, they are
filled again.

Restore into the same installation, or into a new one after `init.sh`:

```bash
docker compose stop host worker portal
./restore.sh /safe/place/20270101T020000Z --replace    # without --replace only into an empty database
docker compose up --detach --wait
```

The content of the database changes completely or not at all. An audit that was running at the time of the backup goes on after the restore.

## Upgrade

```bash
git pull && deploy/build.sh 0.2.0 && cd deploy
./backup.sh /safe/place
# set AUDITMESH_VERSION=0.2.0 in .env and compare example.env and compose.yaml with the changelog
docker compose up --detach --wait
```

The schema is changed first, by the service `migrations`. Meanwhile the old Host still runs and reports that it is not ready. If the migration
fails, the new Host does not start: `docker compose logs migrations`.

**Back to the old version:** the schema cannot go back. Stop `host`, `worker` and `portal`, set the old version in `.env`, restore the
backup made before the upgrade with `--replace`, start. Audits and decisions made in between are lost.

A new major version of PostgreSQL needs a backup before and a restore after it, into a new volume.

## More machines or processes

[Several processes](scaling.md): workers, limits and what they have to share.

## Watch it

[Monitoring](monitoring.md): alerts, metrics, traces, retention and what to do when a secret got out.

## Remove

`docker compose down` keeps the data. `docker compose down --volumes` deletes the database, the evidence and the mirrors.

## When something goes wrong

| Sign | Reason |
|---|---|
| `Run init.sh first` | There is no `.env` in the current directory |
| `No such image: auditmesh-…` | The version in `.env` was not built. AuditMesh is never downloaded from a public registry |
| `host` does not become healthy | `docker compose logs host`. Usually a mistake in `config/`; the message names the line |
| `Access to the path '/run/secrets/…' is denied` | The file is closed for others, see above |
| `executor` does not become healthy | The log names what is not isolated, or the group of the socket is wrong |
| An audit cannot read `/sources/…` | The rights of the directory, see `AUDITMESH_SOURCES_GROUP` |
