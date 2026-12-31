#!/usr/bin/env bash
# Conditions for a release tag. Publishes nothing, only checks.
# Usage: build/release-check.sh <tag> [branch, origin/main by default]
set -euo pipefail

tag=${1:?Usage: build/release-check.sh <tag> [branch]}
branch=${2:-origin/main}
failed=0
fail() { echo "::error::$1"; failed=1; }

if [[ ! "$tag" =~ ^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z]+(\.[0-9A-Za-z]+)*)?$ ]]; then
  fail "Tag $tag is not vX.Y.Z or vX.Y.Z-suffix."
  exit 1
fi

version=${tag#v}
if ! git merge-base --is-ancestor "$tag^{commit}" "$branch"; then
  fail "The commit of $tag is not in $branch, so nobody has checked it."
fi

# The files below are read from the working copy.
if [[ "$(git rev-parse HEAD)" != "$(git rev-parse "$tag^{commit}")" || -n "$(git status --porcelain)" ]]; then
  fail "The working copy is not exactly $tag."
fi

for changelog in CHANGELOG.md CHANGELOG.ru.md; do
  if ! awk -v heading="## [$version]" '/^## \[/ { inside = index($0, heading) == 1; next } inside && /^- / { found = 1 } END { exit !found }' "$changelog"; then
    fail "$changelog has no section ## [$version], or it is empty."
  fi
done

if (( failed )); then exit 1; fi
echo "$tag can be released as version $version."
