# ADR-025. A release is tried out completely before anything is published

**Status:** Accepted for implementation, 2026-12-31. Extends [ADR-022](adr-022-delivery-with-compose.md).

## Context

A release is a set of container images with the files to run them. A published version cannot be taken back. The owner has not allowed any
publication yet, but the way there has to be tested.

## Options

- **When to test:** the published images, or the files before the publication. Chosen: before. The archives of the dry run are installed, upgraded
  and rolled back.
- **How to copy images:** `docker push`, or crane. The identifier Docker shows depends on its storage, and what it pushes can be packed anew. crane
  computes the digest from the archive without an engine, so the manifest names it before the publication. Chosen: crane.
- **What starts the publication:** a tag, or a tag and a switch. GitHub creates a missing environment without protection, so an environment alone
  protects nothing. Chosen: a tag, a variable of the repository and the environment.
- **Vulnerabilities:** stop at any, at high ones, or at high ones with a fix. The first two block releases nobody can repair. Chosen: high and
  critical with a fix.

## Decision

1. `build/release.sh` makes all files from a clean commit: archives, compose files, SBOM, scan, manifest and hashes.
2. Packages of the system are upgraded when an image is built, although the base image is pinned. The images hold no package manager of Node.js.
3. Jobs before the publication can only read. A pull request gets the same dry run without secrets.
4. An existing version in the registry is never replaced. The same content is accepted.
5. The result on GitHub is a draft.

## Consequences

- The same commit gives the same compose files, but not the same images: their packages depend on the day. The digest in the manifest says what was
  tested.
- One platform, linux/amd64. A second one needs a machine of that kind to test it.
- A new vulnerability can stop a release without any change in the code.
- The image of PostgreSQL comes from its publisher and is not scanned here.

## Revisit when

The first release is allowed, or a second platform is needed.
