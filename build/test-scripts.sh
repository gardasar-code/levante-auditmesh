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
exit "$errors"
