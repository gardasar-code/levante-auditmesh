#!/usr/bin/env bash
# Builds the images of one version for the processor of this machine. Needs only Docker.
# Usage: deploy/build.sh <version>, for example 0.1.0
set -euo pipefail

version=${1:?Usage: deploy/build.sh <version>}
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "Not a version: $version" >&2
  exit 1
fi

# Only build/release.sh knows that nothing was changed since the commit.
revision=${AUDITMESH_REVISION:-unknown}
# Without the cache of the last stages the packages of the system are the current ones.
fresh=(--no-cache-filter "runtime,host,executor,portal")
root=$(cd "$(dirname "$0")/.." && pwd)
for image in host executor portal; do
  docker build "${fresh[@]}" --file "$root/deploy/Dockerfile" --target "$image" --build-arg "VERSION=$version" --build-arg "REVISION=$revision" --tag "auditmesh-$image:$version" "$root"
done
