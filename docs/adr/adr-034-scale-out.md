# ADR-034. Several processes of one installation

**Status:** Accepted for implementation, 2026-12-31.

## Context

One Host took all work. A long audit of one workspace kept the others waiting, and a stopped Host stopped everything. ADR-004 put the queue
into PostgreSQL with leases so that several processes become possible. What was missing: limits that hold for all of them, files that all of
them see, a rule for upgrades, and proof.

## Options

- **A. What a further process is.** The same Host behind a balancer, or a process that only takes work. Chosen: only work. The API is not the
  bottleneck, and settings are then read in one place.
- **B. Evidence files.** A directory that all processes see, object storage, or rows in PostgreSQL. Chosen: a common directory. Object
  storage is one more server with credentials, and nobody has asked for it yet; files in the database would make every backup as large as
  the evidence. The interface for files stays, so the choice can change.
- **C. Snapshots of the sources.** Common too, or one cache for each process. Chosen: a cache for each. Git over a network file system is
  slow and locks badly, and a commit is addressed by its content, so every process can get exactly the same one.
- **D. Who may work.** Everybody who reaches the database, or only after a check. Chosen: a check. The mistakes of an operator, such as
  another directory, a wrong clock or an old version, would otherwise lose evidence silently.
- **E. Upgrade.** Old and new versions together, or one after another. Chosen: one after another. Working together would demand schema
  changes that both versions understand, for ever, to save minutes of a queue that waits anyway.

## Decision

1. The command `worker` of the same image runs the queue, the messages, the approved issues and the scheduler. It has health checks and no
   API, no MCP server and no settings file.
2. Quartz is always clustered. A planned moment gives one run, whoever fires it; the unique key of the run stays the second barrier.
3. A process takes work only while the schema is the one it knows, its clock is within 5 seconds of the database, and its evidence directory
   has the mark of the installation. It checks this every 10 seconds, reports the reason and goes on by itself when the reason is gone.
   The schema is checked again in the transaction of every claim, and before the result of a task or of a repair is stored.
4. The mark is a file with a random number. The first process writes it into the database. Only an operator replaces it, with
   `adopt-storage`.
5. Limits of agents, of a workspace and of waiting audits are counted in the database over all processes. The workspace with the least
   running work gets the next free slot. One audit too many is refused with 429 instead of waiting for ever.
6. Correctness still comes from leases and fencing (ADR-004): a process that was taken for dead cannot store a result.
7. Every process says every 10 seconds that it lives, with its version and its common limits. Differences raise an alert and stop nothing.
8. An upgrade goes: backup, migration, new processes. Old ones stop taking work as soon as the schema has changed. Going back means
   restoring the backup.
9. `tests/LoadTest` measures the queue and kills real processes. A small version of it runs in CI.

## Consequences

- Processes on several machines need a common file system, one time source and a git server that hands out a commit by its number.
- Work that is running during a migration loses its result and is done again.
- The first start after this change must not overlap with an older version: that one does not check the schema before a claim and has a
  scheduler without a cluster.
- Limits that live in memory, such as the rate limit of the API, still count for each process.
- Claims go one after another. The measured end is about 200 short tasks per second; an agent needs minutes for one.

## Revisit when

- somebody needs workers where no common file system exists;
- the API itself has to survive the loss of a machine;
- upgrades without a pause are required.
