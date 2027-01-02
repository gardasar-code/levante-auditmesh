# Continuous integration

No check needs a secret or a paid service. A pull request from a fork gets the same checks as one from the owner, with a
read-only token. `pull_request_target` is not used.

| Check | What it does | On your machine |
|---|---|---|
| Build, format and fast tests | Locked restore, Release build with warnings as errors, format, tests | See [CONTRIBUTING](../../CONTRIBUTING.md) |
| Portal | Clean install, npm audit, types, lint, the generated API client is current, tests with at least 80 % coverage, production build | `npm ci && npm run typecheck && npm run lint && npm test && npm run build` in `src/AuditMesh.Portal` |
| Integration, in four parts at the same time | `services`: [synthetic repositories](fixtures.md) and PostgreSQL. `executor`: containers of the executor. `pipeline`: whole audits with these containers. `topology`: the whole topology through Aspire with PostgreSQL in a container, with the [browser tests](../../src/AuditMesh.Portal/e2e) of the portal and axe | `dotnet test --project tests/Tests.Integration -c Release`, `dotnet test --project tests/Tests.Aspire -c Release` |
| Deployment | Builds the images and runs installations of them: audit, restart, backup, upgrade, another database, sandboxes | `dotnet test --project tests/Tests.Deployment -c Release`. With `AUDITMESH_TEST_PREVIOUS=<directory>` also an upgrade from an earlier release; CI has none yet |
| Workflows and scripts | Tests of `build/`, actionlint, shellcheck | `build/test-scripts.sh`, `actionlint`, `shellcheck build/*.sh deploy/*.sh` |
| Secret scan | gitleaks over the whole history | `gitleaks git --config .gitleaks.toml --redact` |
| Dependency review | New vulnerable packages and strong copyleft licenses in a pull request | Restore fails on a known vulnerability in any package |
| Build, scan and install (workflow `Release`) | A [dry run of a release](../operations/releases.md#dry-run), when the delivery changes: SBOM, known vulnerabilities, installation and upgrade from its files | `build/release.sh 0.1.0-dry.1 <directory>`, `build/test-release.sh <directory>` |
| **CI gate** | Combines the jobs of the CI workflow except the dependency review | `build/ci-gate.sh` |
| C# analysis, TypeScript analysis, Workflow analysis | CodeQL with the extended queries | — |
| Scorecard | OpenSSF Scorecard on `main`. The result is an artifact of the run and is not published | — |

## What may be skipped

`build/check-scope.sh` says that the code checks are not needed when only documentation or templates changed. The script is
taken from the target branch, so a pull request cannot turn off its own checks. An unknown file, a missing script or a failed
scope job means that everything runs.

The gate prints a job as `passed`, `not applicable`, `SKIPPED` or `FAILED`. Only the first two let it succeed.

## Updating pinned tools

Dependabot updates packages and actions once a week and merges nothing. The gitleaks and actionlint images are pinned by digest
in `ci.yml`, syft, grype and crane in `build/`, and updated by hand.

## What the owner has to switch on

Workflows do not protect `main` by themselves. After they have run on `main` once:

1. Create the ruleset from [GitHub workflow](github-workflow.md#proposed-ruleset-for-main) with the required checks `CI gate`,
   `Dependency review`, `C# analysis`, `TypeScript analysis` and `Workflow analysis`.
2. Turn on Dependabot alerts.
3. Leave the default setup of code scanning off: it conflicts with `codeql.yml`.
