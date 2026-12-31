#!/usr/bin/env bash
# Builds the images of one version for the processor of this machine. Needs only Docker.
# Usage: deploy/build.sh <version>, for example 0.1.0
set -euo pipefail

version=${1:?Usage: deploy/build.sh <version>}
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "Not a version: $version" >&2
  exit 1
fi

root=$(cd "$(dirname "$0")/.." && pwd)
for image in host executor portal; do
  docker build --file "$root/deploy/Dockerfile" --target "$image" --build-arg "VERSION=$version" --tag "auditmesh-$image:$version" "$root"
done
