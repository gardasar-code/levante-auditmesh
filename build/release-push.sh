#!/usr/bin/env bash
# Copies the images of a release into a registry and writes down where they are.
# A version that exists there with another content is never replaced. The same content is accepted, so a failed run can be repeated.
# Usage: build/release-push.sh <directory of the release> <registry with a slash at the end> <new directory for the result>
# RELEASE_LOGIN: directory with the config.json of "docker login". RELEASE_NETWORK: see crane.sh.
set -euo pipefail

usage="Usage: build/release-push.sh <release> <registry/> <new directory>"
release=$(cd "${1:?$usage}" && pwd)
registry=${2:?$usage}
output=${3:?$usage}
scripts=$(cd "$(dirname "$0")" && pwd)
[[ "$registry" == */ ]] || { echo "The registry has to end with a slash." >&2; exit 1; }
"$scripts/release-verify.sh" "$release"
mkdir "$output"
work=$(mktemp -d)
trap 'rm -r "$work"' EXIT
version=$(jq -r .version "$release/release.json")

{
  echo "# The images of version $version by their content. Use it with: docker compose -f compose.yaml -f compose.images.yaml"
  echo "services:"
} > "$output/compose.images.yaml"
while IFS=$'\t' read -r name digest archive; do
  gzip --decompress --stdout "$release/$archive" > "$work/$name.tar"
  chmod 644 "$work/$name.tar"
  chmod 755 "$work"
  # The manifest was written when the image was built. What is pushed has to be the same.
  [[ "$(RELEASE_NETWORK=none "$scripts/crane.sh" "$work" digest --tarball "/work/$name.tar")" == "$digest" ]] || { echo "$archive does not hold $digest." >&2; exit 1; }
  target=$registry$name:$version
  if found=$("$scripts/crane.sh" "$work" digest "$target" 2>&1); then
    [[ "$found" == "$digest" ]] || { echo "$target exists with another content: $found." >&2; exit 1; }
  elif [[ "$found" == *MANIFEST_UNKNOWN* || "$found" == *NAME_UNKNOWN* ]]; then
    "$scripts/crane.sh" "$work" push "/work/$name.tar" "$target"
    [[ "$("$scripts/crane.sh" "$work" digest "$target")" == "$digest" ]] || { echo "The registry has another content than $digest." >&2; exit 1; }
  else
    # An unclear answer is not a reason to write.
    echo "$found" >&2
    exit 1
  fi

  printf '%s  %s\n' "${digest#sha256:}" "$registry$name" >> "$output/subjects.txt"
  services=${name#auditmesh-}
  if [[ "$services" == host ]]; then services="migrations host"; fi
  for service in $services; do printf '  %s:\n    image: %s@%s\n    pull_policy: missing\n' "$service" "$registry$name" "$digest"; done >> "$output/compose.images.yaml"
done < <(jq -r '.images[] | [.name, .digest, .archive] | @tsv' "$release/release.json")
cat "$output/subjects.txt"
