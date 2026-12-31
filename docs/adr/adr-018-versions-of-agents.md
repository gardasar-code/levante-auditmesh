# ADR-018. Another version of an agent is a new image that passed a rehearsal

Status: accepted, [#27](https://github.com/gardasar-code/levante-auditmesh/issues/27). 31 December 2026. Implements the fifth point of
[ADR-006](adr-006-agent-providers.md), extends [ADR-015](adr-015-executor.md).

## Context

Agents get a new version almost every day, and their output changes without notice. An operator wants recent versions without building
images. An audit takes hours and must not change its tools on the way. An update is code from the internet that will see source code.

## Alternatives

- **The programs update themselves.** Every sandbox would need the way out, and nobody would know which version answered.
- **`npm install` in the executor.** Runs scripts of packages next to the socket of the engine.
- **Pull an image with the tag "latest".** The vendors publish no such images, and a tag proves nothing.
- **Take one file out of a signed package and put it into a copy of the known image.** Chosen.

## Decision

1. The default stays: the image of the settings, by digest. Updates are switched on per recipe, with the policy `Pinned`, `OnStart`,
   `Scheduled` or `Manual`.
2. The programs and their packages are a list in the code. A caller can ask for a version of a known program and for nothing else.
3. The description of a package needs a signature of the registry with a key that is a part of the executor. The hash of the content has
   to be the signed one. The address of the download is made by the executor.
4. Only the program is taken out of the package. The new image is the image of the settings with this one file replaced. No script of a
   package runs, and nothing starts while the image is made.
5. **Rehearsal.** The new image runs in the usual sandbox without any way out. The gateway plays a provider and gives one good answer and
   one refused account. The program has to report its version, the answer, the tokens and the refusal in the form the adapter reads. This
   costs nothing and needs no credential.
6. Which image is in use is one file that is replaced as a whole. Everything that fails before that leaves the version that works.
7. The Host sends the identifier of the run with a job. All jobs of a run use the image of its first one, for up to 14 days after the last.
8. A registry can only lead to a newer version below the next main version. Going back is up to the operator. A version that failed the
   rehearsal or was taken back is not tried again unless somebody asks for it.

## Consequences

- An update needs up to 1.5 GB of space for a moment and a few minutes.
- The rehearsal shows that the program can be understood. It does not show that its answers are as good as before: that is the task of the
  evaluation in #35.
- The holder of the token of the Host can start an update or a rollback. Only signed versions of known programs are possible.
- When npm changes its key, updates stop until the settings or the executor know the new one.
- The attestations of the build are not checked: only one of the two vendors publishes them.

## Revisit when

A vendor publishes signed images, or an agent comes from another registry.
