#!/usr/bin/env bash
# Decides by the changed files whether the code checks are needed. Prints one line for GITHUB_OUTPUT:
#   code=false   only documentation and the issue and PR templates differ
# A file that is not listed here needs every check.
# Usage: build/check-scope.sh <base> <head>
set -euo pipefail

no_code='docs/.*|[^/]*\.md|\.github/ISSUE_TEMPLATE/.*|\.github/pull_request_template\.md|\.github/CODEOWNERS'

# Without --no-renames a file moved from src/ to docs/ would show only its new place.
files=$(git diff --name-only --no-renames "$1" "$2")

# An empty difference is not a reason to skip.
if [[ -n "$files" ]] && ! grep -qvE "^($no_code)$" <<< "$files"; then echo code=false; else echo code=true; fi
