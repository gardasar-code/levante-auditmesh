#!/usr/bin/env bash
# Tests of the scripts that decide what CI checks. A mistake there turns checks off silently.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
errors=0

check() { # name, expected, actual
  if [[ "$2" == "$3" ]]; then echo "ok      $1"; else echo "FAILED  $1: expected '$2', got '$3'"; errors=1; fi
}

scope() { # changed files → output of check-scope.sh
  local repo
  repo=$(mktemp -d "$work/repo.XXXX")
  git -C "$repo" init -q
  git -C "$repo" config core.hooksPath /dev/null
  mkdir -p "$repo/src" && echo old > "$repo/src/Old.cs"
  git -C "$repo" add -A
  commit "$repo" base
  for file in "$@"; do mkdir -p "$repo/$(dirname "$file")"; echo new > "$repo/$file"; done
  if [[ "${MOVE:-}" == 1 ]]; then mv "$repo/src/Old.cs" "$repo/docs/Old.md"; fi
  git -C "$repo" add -A
  commit "$repo" change
  (cd "$repo" && "$root/build/check-scope.sh" HEAD^ HEAD)
}
commit() {
  git -C "$1" -c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false commit -q --allow-empty -m "$2"
}

check "documentation only" code=false "$(scope docs/a.md README.md)"
check "documentation and code" code=true "$(scope docs/a.md src/A.cs)"
check "a workflow" code=true "$(scope .github/workflows/ci.yml)"
check "a Markdown file inside the code" code=true "$(scope prompts/system.md)"
check "nothing changed" code=true "$(scope)"
check "code moved to documentation" code=true "$(MOVE=1 scope docs/a.md)"

gate() { # code, results
  if CODE=$1 RESULTS=$2 "$root/build/ci-gate.sh" > /dev/null; then echo passed; else echo failed; fi
}
check "all passed" passed "$(gate true '{"changes":{"result":"success"},"build":{"result":"success"}}')"
check "one failed" failed "$(gate true '{"changes":{"result":"success"},"build":{"result":"failure"}}')"
check "one cancelled" failed "$(gate false '{"changes":{"result":"success"},"build":{"result":"cancelled"}}')"
check "skipped for documentation" passed "$(gate false '{"changes":{"result":"success"},"build":{"result":"skipped"}}')"
check "skipped although the code changed" failed "$(gate true '{"changes":{"result":"success"},"build":{"result":"skipped"}}')"
check "skipped because the scope is unknown" failed "$(gate '' '{"changes":{"result":"failure"},"build":{"result":"skipped"}}')"

release() { # name, expected, changelog heading, tag, other file → release-check.sh in a repository with one commit
  local repo result=refused
  repo=$(mktemp -d "$work/release.XXXX")
  git -C "$repo" init -q --initial-branch=main
  printf '## [%s]\n\n- Something.\n' "$3" | tee "$repo/CHANGELOG.md" > "$repo/CHANGELOG.ru.md"
  git -C "$repo" add -A
  commit "$repo" one
  if [[ "${ASIDE:-}" == 1 ]]; then git -C "$repo" switch -q -c aside; commit "$repo" aside; fi
  git -C "$repo" tag "$4"
  if [[ -n "${5:-}" ]]; then echo new > "$repo/$5"; fi
  if (cd "$repo" && "$root/build/release-check.sh" "$4" main) > /dev/null 2>&1; then result=accepted; fi
  check "$1" "$2" "$result"
}
release "a release" accepted 1.2.3 v1.2.3
release "a preview" accepted 1.2.3-preview.1 v1.2.3-preview.1
release "a tag that is not a version" refused 1.2 v1.2
release "a version that is not in the changelog" refused 1.2.4 v1.2.3
release "a version the changelog only begins with" refused 1.2.30 v1.2.3
release "a file that is not in the commit" refused 1.2.3 v1.2.3 other
ASIDE=1 release "a commit that is not in main" refused 1.2.3 v1.2.3

printf '# Changelog\n\n## [Unreleased]\n\n- Later.\n\n## [1.0.0] - 2027-01-01\n\n- First.\n\n[1.0.0]: https://example.com\n' > "$work/changelog.md"
check "the notes of a version" "- First." "$(build/release-notes.sh 1.0.0 "$work/changelog.md")"
check "the notes of a dry run" "> Not a release: this version has no section in the changelog.- Later." "$(build/release-notes.sh 2.0.0 "$work/changelog.md" | tr -d '\n')"

verify() { # name, expected, command that changes the files
  local directory=$work/files result=refused
  rm -rf "$directory" && mkdir -p "$directory"
  echo '{ "schemaVersion": 1, "version": "1.0.0", "revision": "r", "platform": "p", "bundle": "bundle", "images": [{ "archive": "image", "sbom": "sbom" }] }' > "$directory/release.json"
  for file in bundle image sbom; do echo "$file" > "$directory/$file"; done
  (cd "$directory" && for file in bundle image release.json sbom; do echo "$(openssl dgst -sha256 -r "$file" | cut -d' ' -f1)  $file"; done > SHA256SUMS && eval "$3")
  if build/release-verify.sh "$directory" > /dev/null 2>&1; then result=accepted; fi
  check "$1" "$2" "$result"
}
verify "files of a release" accepted true
verify "a changed file" refused 'echo more >> image'
verify "a missing file" refused 'rm sbom'
verify "an added file" refused 'echo new > new'

# Only the job that publishes may write, and only for a tag after the owner has switched it on.
workflow=.github/workflows/release.yml
check "rights to write before the publication" 0 "$(sed '/^  publish:/,$d' "$workflow" | grep -c ': write' || true)"
check "secrets in the release" 1 "$(grep -c 'secrets\.\|github\.token' "$workflow" || true)"
check "the condition of the publication" 1 "$(grep -cF "if: github.event_name == 'push' && startsWith(github.ref, 'refs/tags/v') && vars.RELEASE_ENABLED == 'true'" "$workflow" || true)"
exit "$errors"
