#!/bin/sh
# Files of the job: instructions.md, question.json, schema.json and model.txt.
set -eu
export ANTHROPIC_API_KEY="$PROVIDER_KEY"
unset PROVIDER_KEY
mkdir -p "$CLAUDE_CONFIG_DIR" /tmp/empty
cd /tmp/empty
# --bare: no hooks, plugins, memory, CLAUDE.md or saved logins. An empty list of tools: an answer is all that is wanted.
set -- --print --bare --verbose --output-format stream-json --no-session-persistence --disable-slash-commands --strict-mcp-config --tools "" \
  --system-prompt "$(cat /input/instructions.md)" --json-schema "$(cat /input/schema.json)"
if [ -s /input/model.txt ]; then set -- "$@" --model "$(cat /input/model.txt)"; fi
exec claude "$@" < /input/question.json
