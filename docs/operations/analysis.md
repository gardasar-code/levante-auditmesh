[Русский](analysis.ru.md) | **English**

# Facts of compilers

Before the agents start, AuditMesh lets a compiler describe the code: what a method calls and who calls it, which fields it reads or
writes, whether a lock is held there, and where the compiler itself has doubts. An agent gets this next to the files and can follow a path
through other projects.

**Nothing of a repository runs.** Projects are not built, packages are not downloaded, and source generators are not loaded. A fact is a hint and
never evidence: a finding still has to quote the code. The check of a finding does not see the facts.

| | C# | TypeScript and JavaScript |
|---|---|---|
| Works | at once, inside the Host | after you add a recipe to the [executor](executor.md) |
| Module | the nearest `csproj`, with the projects it refers to | the nearest `package.json` |
| Members and calls | yes | yes |
| Fields and properties, locks | yes | no |
| Messages of the compiler | yes | only TypeScript |

## Turn on TypeScript

1. Build the image. The version of the compiler and its hash are fixed in `build/analyzers/typescript`:

   ```bash
   docker build -t auditmesh-analyzer-typescript build/analyzers/typescript
   docker image inspect auditmesh-analyzer-typescript --format '{{.Id}}'
   ```

2. Add a recipe to the executor. It must not have a `Provider`, so it has no network:

   ```bash
   Executor__Recipes__typescript__Image=sha256:…
   Executor__Recipes__typescript__Command__0=describe-code
   Executor__Recipes__typescript__TimeoutSeconds=120
   ```

3. Name the recipe in the Host, which also needs the [address and the token of the executor](tests.md#turn-it-on):
   `Semantics__TypeScriptRecipe=typescript`.

## When facts are missing

The tab "Coverage" and the report list the files under "Analyzed without a compiler", with the reason: invalid syntax, no analyzer, a module
that is too large, a limit of time, an executor that did not answer. **Agents look at these files anyway**, so the audit does not become partial.
The next audit tries again.

| Setting of the Host | Default | Meaning |
|---|---|---|
| `Semantics__MaxModuleFiles` | 3000 | Files of a module together with its references |
| `Semantics__MaxModuleMb` | 24 | Their size |
| `Semantics__TimeoutSeconds` | 120 | Time for one module |
| `Semantics__RepositoryTimeoutSeconds` | 600 | After this no other module of the repository is started |

## Good to know

- Facts are stored as evidence files and expire like them. Unchanged modules are not read again.
- Types from packages are unknown. A call through an interface ends at the interface. `extends` in a `tsconfig.json` is not followed, and
  one package of a monorepo does not see the others.
- New facts do not start a new check of unchanged files. A full audit does.

Why it is so: [ADR-029](../adr/adr-029-facts-of-compilers.md).
