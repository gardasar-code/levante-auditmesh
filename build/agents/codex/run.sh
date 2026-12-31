#!/bin/sh
# Files of the job: instructions.md, question.json, schema.json and model.txt.
set -eu
export CODEX_HOME=/tmp/codex
mkdir -p "$CODEX_HOME" /tmp/empty
codex --version
set -- exec --json --ephemeral --skip-git-repo-check --strict-config --ignore-rules --color never --cd /tmp/empty --output-schema /input/schema.json
if [ -s /input/model.txt ]; then set -- "$@" --model "$(cat /input/model.txt)"; fi
exec codex "$@" - < /input/question.json
