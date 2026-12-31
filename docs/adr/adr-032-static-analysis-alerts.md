# ADR-032. Alerts of other tools are hints for the current code

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-029](adr-029-facts-of-compilers.md).

## Context

Teams already run linters and security scanners. Their alerts can lead an agent to a defect. They are also often wrong, repeat each other and
soon describe lines that have changed. The files come from pipelines, so their content is not trusted.

## Options

- **Who runs the tools.** AuditMesh in its sandbox, or the pipeline of the team. Chosen: the pipeline. It already has the packages, the settings
  and the licenses. AuditMesh would have to build foreign code, which it never does.
- **How the result arrives.** AuditMesh fetches it from each vendor, or the pipeline uploads a file. Chosen: an upload of SARIF 2.1.0. One format
  covers most tools and needs no credential for another server.
- **What an alert is.** A finding of its own, or a hint for the agent. Chosen: a hint. A finding needs evidence in the code and an independent check.
- **When an alert is current.** While its commit is the checked one, or while its file is unchanged. Chosen: the file. Otherwise every commit
  would throw away the results of a nightly scan.
- **What the verifier gets.** The alerts too, or the code alone. Chosen: the code alone. It would repeat the opinion it has to check.

## Decision

1. A source is configured with its repositories and the names of approved tools. An upload for anything else is refused.
2. Every refused upload stays as a row with its reason, the caller and the hash of the file. The pipeline gets the status 422.
3. A file counts as a whole or not at all: another commit, a failed run of the tool or too many results refuse it.
4. Only rule, level, place and a short text without credentials are stored. Snippets, data flows and the file itself are not.
5. A run takes the newest result whose commit it continues. Alerts in files that have changed since are counted as stale and not used.
6. The same rule at the same lines is one alert, in a file and between sources.
7. An agent gets the alerts of its files, the most severe first, 16 KB at most. A link between repositories gets none.
8. A new alert changes the hash of the unit, so unchanged code is checked once more.
9. The report counts what was used, stale and outside, and names alerts at the lines of a finding. An alert without a finding is called neither
   confirmed nor refuted.

## License, scope and egress

| Question | Answer |
|---|---|
| License | AuditMesh contains no tool, no rules and no descriptions of rules. The team runs its tools under its own licenses and approves each by name |
| Scope | A token for uploads has the role `Operator` for named repositories. It can also start audits there |
| Egress | No request leaves AuditMesh. Alert texts go to the same model provider as the code they are about, and nowhere else |

## Consequences

- An audit without uploads works as before and has the same hashes.
- A tool that finds a lot makes audits more expensive: each new alert leads to another check of its unit.
- An alert that is true can stay without a finding, when no profile covers it or the agent did not follow it.

## Revisit when

A tool without SARIF is needed, or measurements show that alerts make agents worse.
