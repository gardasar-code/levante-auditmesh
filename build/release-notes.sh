#!/usr/bin/env bash
# The section of a version from a changelog. Without one, the section "Unreleased" with a warning.
# Usage: build/release-notes.sh <version> <changelog>
set -euo pipefail

section() { # heading
  awk -v heading="## [$1]" '/^## \[/ { inside = index($0, heading) == 1; next } /^\[[^]]*\]: / { next } inside { print }' "$2"
}

notes=$(section "$1" "$2")
if [[ -z "${notes//[[:space:]]/}" ]]; then
  notes="> Not a release: this version has no section in the changelog."$'\n'$(section Unreleased "$2")$(section "Не выпущено" "$2")
fi
printf '%s\n' "$notes" | sed '/./,$!d'
