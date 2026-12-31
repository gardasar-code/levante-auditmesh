[Русский](CONTRIBUTING.ru.md) | **English**

# Contributing

The rules follow [ADR-001](docs/adr/adr-001-engineering-conventions.md). Build and test commands are added together with the
solution ([#3](https://github.com/gardasar-code/levante-auditmesh/issues/3)).

## Rules

- Identifiers, code comments, XML docs, log and exception messages, CI, commits, issues and pull requests are in English.
- User documentation is in English with a Russian copy next to it in a `*.ru.md` file; a change goes into both files.
  Architecture decisions, documents in `docs/development` and `AGENTS.md` are in English only.
- Never publish private data: names, paths, addresses, source or findings of private repositories, credentials, raw model
  transcripts. Examples and fixtures are synthetic and written for this project.
- Do not copy code, prompts or test sets from other projects without a license check recorded in the pull request.
- Every new behavior has a test, including the way it fails. A skipped test is reported as skipped, not as passed.

## Branches and pull requests

- A task is a GitHub issue from the [roadmap](docs/roadmap/README.md). Branch from `main`:
  `feature/<issue number>-<short>`, for example `feature/3-solution-scaffold`.
- One bounded task per pull request. `Closes #N` only when every acceptance criterion is met, otherwise `Refs #N`.
- Every commit is a complete step that builds, with a subject `type: what was done` (`feat`, `fix`, `test`, `docs`,
  `build`, `ci`) and no body.
- A task that depends on an unmerged pull request is stacked: its pull request targets the branch of the previous one. See
  [stacked pull requests](docs/development/github-workflow.md#stacked-pull-requests).
- Only the owner merges, changes repository settings and creates `v*` tags.

## Changelog

[`CHANGELOG.md`](CHANGELOG.md) and [`CHANGELOG.ru.md`](CHANGELOG.ru.md) follow [Keep a
Changelog](https://keepachangelog.com/en/1.1.0/). The author of a pull request adds an entry to "Unreleased" in both files
when a user or an operator will notice the change: `**Area:** what changed (#issue number)`.
