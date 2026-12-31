[Русский](tests.ru.md) | **English**

# Regression tests

AuditMesh can try to show a confirmed defect with a test. An agent writes the test, the [executor](executor.md) runs it in a sandbox
**without a network and without credentials**. It is off until you allow it for a repository. Without the executor nothing is executed, and
the finding rests on the source alone.

| Result | Meaning |
|---|---|
| Reproduced | The test of the defect failed, and a control with the same code passed |
| Not reproduced | Both passed. This does not refute the defect: the test can miss it |
| Inconclusive | No usable result. The reason is shown, for example no build, a time limit or no recipe |

**A test never changes the verdict.** It is written by a model and runs together with the analyzed code, which could influence the report. It
helps a person to decide. The test, its result and the digest of the image are stored as a file with the evidence.

## Turn it on

1. Build an image with everything the tests need. For the test runner of Node.js there is a ready one:

   ```bash
   docker build -t auditmesh-tests-node build/tests/node
   docker image inspect auditmesh-tests-node --format '{{.Id}}'
   ```

2. Add a recipe to the executor. It must not have a `Provider`: a recipe that can call something is refused for tests.

   ```bash
   Executor__Recipes__node-tests__Image=sha256:…
   Executor__Recipes__node-tests__Command__0=run-tests
   Executor__Recipes__node-tests__TimeoutSeconds=300
   ```

3. Tell the Host where the executor is: `Sandbox__Url=http://127.0.0.1:5390` and `Sandbox__TokenFile` with the path of the file that holds
   its token.
4. Allow it in the settings of the repository:

   ```yaml
   repositories:
     - id: orders-web
       source: { kind: local, path: /sources/orders-web }
       tests:
         recipe: node-tests
         directory: tests/regression
         framework: "node:test and node:assert, TypeScript without a build, no packages"
   ```

`framework` goes to the agent. Say which language, framework and packages the image has.

## Your own image

- `/input/repository` holds the committed files and the new test, `/input/test.txt` its path. Both are read-only. Copy what you need to
  `/tmp`, the only writable directory. Programs cannot be started from there.
- Print a **JUnit report** to the standard output and nothing else. Send everything else to the standard error, which is thrown away.
- **Install packages when you build the image**, only from a reviewed lock file and without install scripts where that is possible. A job
  cannot download anything. Keep credentials of a package source out of the image: use build secrets.
- Rebuild the image when the dependencies of the repository change. Until then such tests end as inconclusive.

## Limits

- At most 48 MB and 19,000 files of a repository, and `MaxInputMb` of the executor. Links and submodules are left out.
- A contract between two repositories is tested in the first one that has a recipe, without the other.
- Only the image for Node.js is part of the project. Images for .NET and other platforms are up to you.
