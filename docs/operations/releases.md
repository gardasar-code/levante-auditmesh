[Русский](releases.ru.md) | **English**

# Releases

> **There is no release yet.** The files below are made by a dry run in CI. Nothing is published until the owner allows it.

## What a release consists of

| File | Content |
|---|---|
| `release.json` | Version, commit, platform, last change of the database schema, digests of the images |
| `auditmesh-<version>-compose.tar.gz` | Everything for an [installation](deployment.md) except the images |
| `images/` | Three images as archives: host, executor and portal. Only in the dry run; a release has them in the registry |
| `sbom/` | Contents of every image, CycloneDX |
| `scan/` | Known vulnerabilities at the time of the build. Only in the dry run |
| `compose.images.yaml` | The images by digest instead of by version. Only in a release |
| `SHA256SUMS` | Hashes of all files |

The images are built for linux/amd64. On another processor [build them yourself](deployment.md#first-start).

## Install from a release

```bash
sha256sum --check --ignore-missing SHA256SUMS
gh attestation verify auditmesh-0.1.0-compose.tar.gz --repo gardasar-code/levante-auditmesh
tar -xzf auditmesh-0.1.0-compose.tar.gz && cp compose.images.yaml auditmesh-0.1.0 && cd auditmesh-0.1.0
./init.sh 0.1.0
echo COMPOSE_FILE=compose.yaml:compose.images.yaml >> .env
docker compose up --detach --wait
```

The digest fixes the content: nobody can put another image under the same version.

## Upgrade and way back

1. Read the changelog. Compare `database.migration` in both `release.json` files: when it differs, the schema changes and **only a backup leads
   back**.
2. `./backup.sh /safe/place`
3. Replace `compose.yaml`, `compose.images.yaml` and the scripts with the new ones. Keep `.env`, `config/`, `secrets/` and `sources/`. Set the new
   `AUDITMESH_VERSION` in `.env`.
4. `docker compose up --detach --wait`

Back to the old version: `docker compose stop host portal`, the old files and the old version, then, if the schema changed,
`./restore.sh <backup> --replace`, then start. CI tries both directions with the files of the release.

## Make a release

For the owner.

### Dry run

`build/release.sh <version> <new directory>` needs Docker, git, `jq` and `openssl`. It refuses a working copy with changes. In GitHub the workflow
`Release` does the same after `Run workflow` and for a pull request that changes the delivery. Those runs have no right to write and no secrets.

| Step | Stops the release when |
|---|---|
| All checks of [CI](../development/ci.md) | One of them fails |
| Images | They cannot be built from the commit |
| Scan | A known vulnerability of severity high or critical has a fix. Exceptions with a reason are in `build/grype.yaml` |
| Copy into a registry | The try-out with a registry in a container fails, or an existing version would be replaced |
| Installation | Start, audit, backup, upgrade or the way back fails with exactly these files |

A vulnerability without a fix does not stop a release, it is in `scan/`. Read it before you tag.

### Once, before the first release

1. Protect tags `v*` with a ruleset: only the owner creates them, nobody moves or deletes them.
2. Create the environment `release`, only for tags `v*`, with yourself as the reviewer.
3. Set the variable `RELEASE_ENABLED` of the repository to `true`. **Without it a tag publishes nothing.**

### Every time

1. A pull request closes the section `Unreleased` in both changelogs: `## [0.1.0] - 2027-01-15`.
2. A dry run on `main` succeeds.
3. Tag the commit and push the tag:

   ```bash
   git fetch origin && git switch --detach origin/main && git tag --sign v0.1.0 --message v0.1.0 &&
     build/release-check.sh v0.1.0 && git push origin v0.1.0
   ```

4. The workflow copies the images to `ghcr.io/gardasar-code/`, signs their origin and creates a **draft** on GitHub.
5. After the first release make the packages public. Read the draft and publish it.

If the job `Publish` fails halfway, run it again: equal images are accepted, different ones are never replaced.

### Take a release back

A published version is never changed or reused.

1. Mark it in the release on GitHub and in both changelogs as withdrawn, with the reason and the version to go to.
2. Release the fixed version with a higher number.
3. Delete images only if they hold a secret, and replace the secret first: somebody may have a copy.

## What is not proven

The copying to `ghcr.io`, the signature of the origin and the draft have never run, because that would be a publication. The same script was tried
with a local registry.
