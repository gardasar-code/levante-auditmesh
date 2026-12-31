#!/usr/bin/env bash
# Checks the files of a release: nothing is missing, added or changed, and the manifest names files that exist.
# Usage: build/release-verify.sh <directory>
set -euo pipefail

cd "${1:?Usage: build/release-verify.sh <directory>}"
fail() { echo "$1" >&2; exit 1; }

[[ -f SHA256SUMS && -f release.json ]] || fail "SHA256SUMS or release.json is missing."
listed=$(cut -c67- SHA256SUMS)
actual=$(find . -type f ! -name SHA256SUMS | sed 's|^\./||' | LC_ALL=C sort)
[[ "$listed" == "$actual" ]] || fail "The files are not the ones in SHA256SUMS: $(diff <(echo "$listed") <(echo "$actual") | grep '^[<>]' | tr '\n' ' ')"
while read -r hash file; do
  [[ "$(openssl dgst -sha256 -r "$file" | cut -d' ' -f1)" == "$hash" ]] || fail "$file was changed."
done < SHA256SUMS

[[ "$(jq .schemaVersion release.json)" == 1 ]] || fail "This format of release.json is not known."
while read -r file; do
  [[ -f "$file" ]] || fail "release.json names $file, which does not exist."
done < <(jq -r '.bundle, (.images[] | .archive, .sbom)' release.json)
jq -r '"Version \(.version), commit \(.revision), \(.platform), \(.images | length) images: complete and unchanged."' release.json
