# ADR-029. Facts of compilers help an agent and prove nothing

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-013](adr-013-infrastructure-project.md).

## Context

An agent gets the files of one unit. Who calls a method from another project, or which other method writes the same field, it can only guess.
A compiler knows this. But building a repository runs its code: project files, source generators, analyzers and install scripts are programs.

## Options

- **How deep the analysis goes.** Build the project in a sandbox with its packages, or give the sources to the compiler as plain text. A build
  needs a network or an image for every repository. Chosen: plain text. Types from packages stay unknown.
- **Where C# is read.** In the sandbox, or in the Host. The Host already reads syntax with Roslyn, and compiling text to a model in memory runs
  nothing of it. Chosen: the Host, with limits on size and time.
- **Where TypeScript is read.** Its compiler needs Node.js. The Host has none and starts no foreign programs. Chosen: a recipe of the executor
  without a network.
- **What a fact is worth.** Evidence, or a hint. Chosen: a hint. Evidence is still only a quoted place in a committed file.

## Decision

1. Files belong to the nearest `csproj` or `package.json` above them. A C# module is read together with the projects it refers to. Project files
   are searched for a few words and never evaluated.
2. For every member the analyzers give its lines, numbers of branches, loops, exits, awaits, catches and locks, and the code of the
   repository it calls. For C# also the fields and properties it reads or writes, and whether a `lock` surrounds the place.
3. Messages of the compilers come from a short list that a reader can check in the text. Errors about types are left out: without packages
   most of them would be wrong.
4. The facts of a module are a file addressed by its content. Its key is the hash of the version of the analyzer and of the git ids of all
   files that were read, so the same key always means the same facts, and unchanged modules are not read again. Each file in it names its git id.
5. The analyzing agent gets the facts about its files, at most 32 KB, with the number of what was left out. The verifier does not get
   them: it has to find the defect in the code alone.
6. Missing facts are a gap of the kind `withoutFacts`: a file with invalid syntax, no analyzer, a limit. The files are analyzed anyway, so
   such a gap does not make an audit partial.
7. The answer of the sandbox has to have exactly the expected form. Otherwise all of it is thrown away.

## Consequences

- Calls through an interface end at the interface. Reflection, dependency injection and generated code are invisible.
- The compiler of C# runs in the process of the Host. A source made to be slow costs one thread until the compiler looks at its limit.
- Files that were checked before the analyzers existed are not checked again until they change or somebody starts a full audit.
- Another version of .NET in the Host is another analyzer: all modules are read once more.

## Revisit when

The evaluation shows that facts do not improve the findings, or an installation has images that can build its repositories.
