# ADR-011. Evidence, finding identity and retention

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

A finding has to survive line shifts and repeated runs without duplicates. Its evidence has to stay checkable. The source
code of the analyzed repositories is sensitive.

## Alternatives

- **Identity from title and line.** Breaks with every edit and every rephrasing by a model.
- **Similarity decided by a model.** Not reproducible, and may merge different defects.
- **A deterministic fingerprint, with a model only as an adviser for near matches.** Chosen.

## Decision

1. **Fingerprint:** SHA-256 over a versioned canonical form of workspace, repositories, rule, semantic anchors (symbol,
   route, package) and root cause signature. It contains no line, title, severity, model or date. It is unique within a
   workspace. Renames are kept as aliases.
2. **Anchor:** repository, full SHA, path, line range and hash of the referenced lines. The controller checks it against the
   snapshot. A candidate with an anchor that does not exist is rejected.
3. **Verdict:** confirmed, refuted (needs contradicting evidence) or inconclusive. A failed tool or a missing proof is
   neither a refutation nor a proof.
4. **Lifecycle:** a finding is resolved only when the current source was checked and the defect is absent. A finding that was
   not mentioned stays open and is marked as not verified. History is append-only; the current state is a projection.
5. Severity, confidence and priority are separate. There is no overall quality score.
6. **Artifacts** are files outside the database, addressed by their SHA-256. PostgreSQL keeps the reference, digest, size,
   sensitivity, expiry and only a bounded redacted excerpt. Access is authorized before the file is opened.
7. **Retention defaults:** findings and their history are kept. Reports and evidence are kept for 180 days, or longer while
   an open finding refers to them. Mirrors are kept until the repository is removed. Raw agent transcripts are not stored,
   unless an installation asks for it ([ADR-039](adr-039-questions-and-answers.md)).

## Consequences

- A model that names the root cause differently creates a second finding. Rules and signatures therefore come from closed
  lists where possible, and a person can merge findings.
- A backup needs the database and the artifact directory together.

## Revisit when

The evaluation (#35) measures too many duplicates, or a legal retention requirement appears.

## Follow-up

#8 (tables), #15 (verification and artifacts), #16 (lifecycle), #34 (cleanup and backup).
