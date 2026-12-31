# GitHub workflow

How work moves through GitHub, and which repository settings are really applied. The reasons are in
[ADR-001](../adr/adr-001-engineering-conventions.md).

## Stacked pull requests

A pull request that depends on an unmerged one targets that branch, and its description starts with `Stacked on #N`.

History is linear in every branch: no merge commits. A branch takes changes of its base by rebase, and is then pushed with
`--force-with-lease`. Local settings that prevent an accidental merge: `git config merge.ff only`, `git config pull.rebase true`.

1. Review and merge from the bottom.
2. After a merge, retarget the next pull request to `main` and rebase it: `git rebase --onto origin/main <old base>`. A rebase
   merge rewrites commits, so without this the same change appears twice.
3. `Closes #N` works only when the pull request targets `main`.

## Repository settings

Observed through the GitHub API on 31 December 2026. "Proposed" is not applied: settings are changed by the owner
or on their direct request.

| Setting | Observed | Proposed |
|---|---|---|
| Visibility, default branch | Public, `main` | No change |
| Ruleset "Linear history", all branches, no bypass | On | No change |
| Other rules for `main` | None | Ruleset below |
| Merge methods | Rebase only | No change |
| Delete branch after merge | Off | On |
| Tag protection for `v*` | None | Creation by the administrator only; no update or deletion |
| Default workflow token | Read, cannot approve pull requests | No change |
| Allowed actions | All, SHA pinning not required | Require SHA pinning |
| Private vulnerability reporting | On | No change |
| Secret scanning and push protection | On | No change |
| Dependabot alerts and security updates | Off | On |
| Code scanning default setup | Not configured | Keep off, CodeQL runs from a workflow (#4) |
| Labels | GitHub defaults | Add `security`, `supply-chain`, `dependencies`, `architecture`, `needs-decision` |

### Proposed ruleset for `main`

Same as the active ruleset of Keyshift, without bypass: no deletion, no force push, linear history, changes only through a
pull request with resolved conversations, rebase as the only method, required status checks with an up-to-date branch.
Required approvals stay at zero while there is one maintainer: nobody can approve their own pull request.

Required checks are listed in [Continuous integration](ci.md#what-the-owner-has-to-switch-on). They are added only after the
workflows have run at least once. A required check with a name that never
reports blocks every pull request.
