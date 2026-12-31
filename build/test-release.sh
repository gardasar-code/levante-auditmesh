#!/usr/bin/env bash
# Tries out the copying of a release into a registry, with a registry that lives only for this test. Nothing leaves the machine.
# Usage: build/test-release.sh <directory of the release>
set -euo pipefail

release=$(cd "${1:?Usage: build/test-release.sh <release>}" && pwd)
cd "$(dirname "$0")/.."
work=$(mktemp -d)
registry=auditmesh-release-test-$$
trap 'docker rm --force --volumes "$registry" > /dev/null; rm -r "$work"' EXIT
docker run --detach --name "$registry" registry:3@sha256:b16f50434f3fc0f545c4b340b166b0d80f229c027859729bff1407396d006586 > /dev/null
export RELEASE_NETWORK=container:$registry
for _ in {1..30}; do
  if docker exec "$registry" wget -q -O /dev/null http://127.0.0.1:5000/v2/; then break; fi
  sleep 1
done

failed=0
check() { # name, expected exit code, command
  local code=0
  "${@:3}" > "$work/out" 2>&1 || code=$?
  if [[ "$2" == "$code" ]]; then echo "ok      $1"; else echo "FAILED  $1: exit code $code"; cat "$work/out"; failed=1; fi
}

check "images are copied" 0 build/release-push.sh "$release" localhost:5000/audit/ "$work/first"
check "the same release again" 0 build/release-push.sh "$release" localhost:5000/audit/ "$work/second"
check "the same result" 0 diff -r "$work/first" "$work/second"

version=$(jq -r .version "$release/release.json")
check "somebody else has the version" 0 build/crane.sh "$work" copy "localhost:5000/audit/auditmesh-host:$version" "localhost:5000/other/auditmesh-executor:$version"
check "another content is not replaced" 1 build/release-push.sh "$release" localhost:5000/other/ "$work/third"
check "a registry that does not answer" 1 build/release-push.sh "$release" localhost:5001/audit/ "$work/fourth"

mkdir "$work/bundle"
tar -xzf "$release/$(jq -r .bundle "$release/release.json")" -C "$work/bundle" --strip-components 1
cp "$work/first/compose.images.yaml" "$work/bundle"
images=$(cd "$work/bundle" && AUDITMESH_VERSION=$version docker compose --profile '*' -f compose.yaml -f compose.images.yaml config --images | grep -c '^localhost:5000/audit/auditmesh-.*@sha256:' || true)
if [[ "$images" == 4 ]]; then echo "ok      the installation uses the digests"; else echo "FAILED  the installation uses the digests: $images images"; failed=1; fi
exit "$failed"
