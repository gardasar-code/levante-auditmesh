#!/usr/bin/env bash
# Builds everything a release consists of, for the processor of this machine. Publishes nothing and needs no credential.
# The version database of the scanner is the only thing downloaded besides base images and packages.
# Usage: build/release.sh <version> <new directory>
set -euo pipefail

version=${1:?Usage: build/release.sh <version> <new directory>}
output=${2:?Usage: build/release.sh <version> <new directory>}
cd "$(dirname "$0")/.."

# Pinned by digest and updated by hand.
syft=anchore/syft:v1.58.0@sha256:1be4f32a53fdf0e20751603b88a26853044648089a017cc5cad7f5778a9fda03
grype=anchore/grype:v0.124.0@sha256:4a04a5aa499cf7b31034a7a64adc098d642ab35b76535db878503dfacf8e9a77

if [[ -e "$output" ]]; then
  echo "$output already exists. A release is never written over another one." >&2
  exit 1
fi

# The commit is written into the images and the manifest, so it has to be the truth.
if [[ -n "$(git status --porcelain)" ]]; then
  echo "The working copy has changes that are not in a commit." >&2
  exit 1
fi

revision=$(git rev-parse HEAD)
created=$(git show --no-patch --format=%cI HEAD)
mkdir -p "$output/images" "$output/sbom" "$output/scan"
output=$(cd "$output" && pwd)

AUDITMESH_REVISION=$revision deploy/build.sh "$version"
platform=$(docker image inspect --format '{{.Os}}-{{.Architecture}}' "auditmesh-host:$version")
images=()
for name in host executor portal; do
  image=auditmesh-$name
  archive=$image-$version-$platform.tar
  docker save --output "$output/images/$archive" "$image:$version"
  chmod 644 "$output/images/$archive"
  digest=$(RELEASE_NETWORK=none build/crane.sh "$output/images" digest --tarball "/work/$archive")
  docker run --rm --network none --read-only --tmpfs /tmp --env SYFT_CACHE_DIR=/tmp --env SYFT_CHECK_FOR_APP_UPDATE=false --volume "$output/images:/images:ro" "$syft" scan "docker-archive:/images/$archive" \
    --source-name "$image" --source-version "$version" --output cyclonedx-json > "$output/sbom/$image-$version.cdx.json"
  gzip --no-name -9 "$output/images/$archive"
  images+=("$(jq --null-input --arg name "$image" --arg digest "$digest" \
    --arg archive "images/$archive.gz" --arg sbom "sbom/$image-$version.cdx.json" '{ $name, $digest, $archive, $sbom }')")
done

# What an operator needs besides the images. The same commit always gives the same bytes.
git archive --format=tar --mtime="$created" --prefix="auditmesh-$version/" --add-file=LICENSE --add-file=CHANGELOG.md --add-file=CHANGELOG.ru.md \
  HEAD:deploy compose.yaml example.env init.sh backup.sh restore.sh database.sh | gzip --no-name -9 > "$output/auditmesh-$version-compose.tar.gz"

build/release-notes.sh "$version" CHANGELOG.md > "$output/release-notes.md"
build/release-notes.sh "$version" CHANGELOG.ru.md > "$output/release-notes.ru.md"

migration=$(basename "$(find src/AuditMesh.Persistence.Postgres/Migrations -name '*_*.Designer.cs' | LC_ALL=C sort | tail -1)" .Designer.cs)
printf '%s\n' "${images[@]}" | jq --slurp --arg version "$version" --arg revision "$revision" --arg created "$created" --arg platform "${platform/-//}" \
  --arg bundle "auditmesh-$version-compose.tar.gz" --arg migration "$migration" \
  '{ schemaVersion: 1, $version, $revision, $created, $platform, $bundle, database: { $migration }, images: . }' > "$output/release.json"

# A known vulnerability that has a fix stops the release. One without a fix is in the report.
status=0
mkdir -p "$output/.grype"
for name in host executor portal; do
  docker run --rm --user "$(id -u):$(id -g)" --read-only --env TMPDIR=/cache --env GRYPE_DB_CACHE_DIR=/cache --env GRYPE_CHECK_FOR_APP_UPDATE=false \
    --volume "$output/.grype:/cache" --volume "$output:/release:ro" --volume "$PWD/build/grype.yaml:/grype.yaml:ro" "$grype" \
    --config /grype.yaml "sbom:/release/sbom/auditmesh-$name-$version.cdx.json" --output json > "$output/scan/auditmesh-$name-$version.json" || status=1
  jq -r --arg name "$name" '[.matches[].vulnerability | { severity, fixed: (.fix.state == "fixed") }] | group_by(.severity)
    | map("\(.[0].severity) \(length) (\(map(select(.fixed)) | length) with a fix)") | "\($name): " + (if length == 0 then "nothing known" else join(", ") end)' \
    "$output/scan/auditmesh-$name-$version.json"
done
# Only this directory, which was created above.
rm -r "$output/.grype"

sums=$(cd "$output" && find . -type f | sed 's|^\./||' | LC_ALL=C sort | while read -r file; do
  printf '%s  %s\n' "$(openssl dgst -sha256 -r "$file" | cut -d' ' -f1)" "$file"
done)
printf '%s\n' "$sums" > "$output/SHA256SUMS"
if (( status )); then
  echo "The scanner failed or found a vulnerability of high severity that has a fix. See $output/scan." >&2
  exit 1
fi

build/release-verify.sh "$output"
