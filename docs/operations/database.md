[Русский](database.ru.md) | **English**

# Database

AuditMesh keeps its state in one PostgreSQL 18 database, in the schema `auditmesh`. The tables of the scheduler are in the schema `quartz`.

## Schema

The Host does not change the schema. Run the migration as a separate step before a new version starts:

```bash
export ConnectionStrings__auditmesh="Host=...;Database=auditmesh;Username=...;Password=..."
dotnet Levante.AuditMesh.Host.dll migrate
```

With `Database__PasswordFile` the password comes from a file and is left out of the connection string.

The command can be repeated and exits with a code other than zero after a failure. While the schema is older or newer than the
version needs, `/health/ready` answers 503 and `/health/live` stays 200.

## Evidence files

`Artifacts__Directory` holds the evidence, one file per SHA-256. Put it on a permanent volume. The files contain excerpts of source code.
A damaged file is reported and not shown. Files are kept for 180 days, see [Retention](monitoring.md#retention).

## Backup

In an installation with Compose use [`backup.sh`](deployment.md#backup). By hand:

```bash
pg_dump -Fc auditmesh > auditmesh.backup
pg_restore --exit-on-error -d auditmesh_new auditmesh.backup
```

Restore into an empty database. The backup contains findings with short excerpts of source code: protect it like the code itself. It
contains no credentials. Files of evidence are stored outside the database and have to be copied together with it.

There are no downgrades. To return to the previous version, restore the backup made before the migration.
