# ADR-005. Immutable snapshots and a typed dependency graph

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

Branches move while an audit runs. A cross-repository defect is only meaningful for a specific set of commits. The analyzed
repository may be hostile: hooks, symlinks, submodules, configuration.

## Alternatives

- **Analyze the working copy.** Mixes in uncommitted work and changes under the feet of the run.
- **A worktree inside the user's repository.** Writes into the original.
- **A graph database.** Another store for a graph that fits in memory per workspace.
- **Own mirror, files read from git objects, edges in PostgreSQL.** Chosen.

## Decision

1. A run first resolves every repository to a full commit SHA. This **commit vector** is stored and never changes; a rerun
   uses it, "audit the current head" is a new run.
2. Files are read from git objects in a mirror owned by AuditMesh. The original repository is never written to, not even by
   a fetch. Local sources are mounted read-only.
3. Git runs with isolated configuration: no system or user config, no hooks, no credential helpers, no submodules, no file
   filters, an allowlist of protocols and hosts. A symlink is recorded and not followed.
4. A changed or missing baseline (rebase, new policy, lost commit) falls back to a full audit and says so.
5. Edges point **from consumer to provider** and carry a type, both snapshots, source locations, how the link is known
   (declared, static, discovered) and its strength (strong, weak, unknown). Matching a name or route alone is weak.
6. A declared edge limits the scope. It does not prove that the consumer uses the provider at run time.
7. The graph is stored as rows, loaded per workspace and traversed in memory with limits on depth and size and with
   protection from cycles.

## Consequences

- Uncommitted changes are never audited. The interface has to say so.
- Mirrors take disk space. One nobody used for 30 days is removed, and an alert comes before the disk is full (#113). Use decides and not the
  settings: a waiting run keeps its own settings, and a new address leaves the old mirror behind. A lock on a file next to the mirror
  protects one in use.
- Trees and facts are read again by every task and not cached. Measured on this repository with 1106 files: 32 ms for the tree and 5 ms for
  the largest facts, next to 96 seconds of a task with an agent.

## Revisit when

A workspace graph no longer fits in memory, or a benchmark shows value in embeddings.

## Follow-up

#10 (snapshots), #14 (graph).
