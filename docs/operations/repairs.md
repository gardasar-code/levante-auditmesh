[Русский](repairs.ru.md) | **English**

# Repairs

An agent can write a small repair for a finding. A test decides whether it works, an administrator decides whether it leaves the installation,
and **the people of the repository decide whether it is merged**. AuditMesh merges nothing.

> Repairs are off. GitHub and GitLab were tested against stand-ins only, and no repair of a real model was tried yet: begin with a private
> project for trials. Read the [threat review](../security/remediation.md) first.

## Turn it on

```yaml
repositories:
  - id: orders-web
    source: { kind: local, path: /sources/orders-web }
    tests: { recipe: node-tests, directory: tests/regression, framework: "node:test, TypeScript without a build" }
    repair:                             # allows to ask for a repair and to read it
      publish:                          # allows to publish it. Leave it out at first
        kind: gitHub                    # gitLab, or fake: keeps everything in memory
        project: example/orders-web
        credentialsRef: secret:orders-repairs
```

`repair: {}` is enough to read repairs. `apiUrl`, `allowPublic`, the allowed hosts and the file of the token work as for
[issues](publishing.md#issues). A repair can be published only when the finding has a [regression test](tests.md) that showed the defect.

**Before you allow publishing:**

1. Make an account or a token only for this project. It has to write branches and pull or merge requests, and nothing else. Do not reuse the
   token for issues.
2. Protect the branch in the settings, and require a review for it. The account must not be able to pass by this rule.
3. **Look at the pipelines.** A new branch starts them with code that a model wrote. Jobs with secrets or access to other systems must not run
   for branches named `auditmesh/repair-…` without a person.

## Steps

Everything is on the page of the finding under "Repair", and in the API:

1. **Ask.** `POST /findings/{id}/patches` with the `commit` of the finding. Operators can do it. The agent gets the code of the evidence, so this
   costs calls like an audit.
2. **Read.** `GET /patches/{id}` shows the change and what the test says.
3. **Approve.** `POST /patches/{id}/approve` with the `contentHash`. Only administrators can do it, within seven days.
4. **Merge or refuse** the request on the server, as with every other change. The next audit then says whether the defect is gone.

| State | Meaning |
|---|---|
| `requested` | The agent writes, or the test runs |
| `proposed` | It can be read. `check` says whether it can be approved: only `repaired` can, in time, and while the finding and the place in the settings are the same. A decision about the finding needs a new repair. `obstacle` and the portal name what is in the way |
| `failed` | There is no repair. Often the agent says that no small and safe one exists |
| `approved` | It is being published. With a reason: it was tried and will be tried again |
| `published` | A branch `auditmesh/repair-…` and a draft of a request exist |
| `outdated` | The branch or the finding has changed, and nothing is outside. Let the finding be checked again and ask for a new repair |
| `blocked` | A person has to act, the reason says how: correct a credential, a permission or the settings, then `/retry`; or `/withdraw`, when something can be outside already |
| `withdrawing`, `withdrawn` | It was refused, or taken back |

| Result of the test | |
|---|---|
| `repaired` | The test fails without the change and passes with it |
| `stillFails` | The defect is still there |
| `inconclusive`, `notTested` | No usable result, or the finding has no test |

**Taking it back.** `POST /patches/{id}/withdraw` closes the request and removes the branch. Give a `reason`, the next reader sees it.
This also works after an attempt that failed half way. A branch with commits of other people stays. A merged change can only be reverted in the repository.

## Limits

- One repository, up to 5 source files and 200 lines, only files of the evidence. Files that are known as tests, configuration or
  parts of builds and pipelines are refused. A tool of yours can use a file with an ordinary name: look at the path, too.
- Only the test of the finding runs, not the whole suite. Your pipeline has to do that.
- The changed code could influence the report of the test. **Review the change like that of a stranger.**
- The branch must be at the same commit as the finding. On a busy branch that takes several attempts.
- The approval is for the server, the project and the branch in the settings. When one of them changes, the patch is blocked.
- Lines with removed credentials are hidden in the diff, too.
- AuditMesh does not follow what happens to the request afterwards.
- There are no MCP tools for repairs.
