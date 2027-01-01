#!/bin/sh
# Files of the job: instructions.md, question.json, schema.json and model.txt.
set -eu
mkdir -p "$HOME" /tmp/empty
cd /tmp/empty
opencode --version
# The program has no option for a schema. As response_format it would stop many models from thinking, so it is a part of the instructions.
{
  cat /input/instructions.md
  printf '\n\nAnswer with one JSON object that follows the JSON schema below. Write nothing before or after it.\n\n'
  cat /input/schema.json
} > /tmp/instructions.md
model=$(tr -d '\r\n' < /input/model.txt | sed 's/[\\"]/\\&/g')
# No tools, and no second call for a title or a summary: an answer is all that is wanted.
cat > "$OPENCODE_CONFIG" <<JSON
{
  "autoupdate": false, "share": "disabled", "snapshot": false, "compaction": { "auto": false, "prune": false },
  "permission": { "*": "deny" }, "tools": { "*": false }, "enabled_providers": ["server"],
  "agent": {
    "title": { "disable": true },
    "audit": { "mode": "primary", "prompt": "{file:/tmp/instructions.md}", "permission": { "*": "deny" }, "tools": { "*": false } }
  },
  "provider": {
    "server": {
      "npm": "@ai-sdk/openai-compatible", "name": "server",
      "options": { "baseURL": "http://provider:8080/v1", "apiKey": "{env:PROVIDER_KEY}" },
      "models": { "model": { "id": "$model", "name": "model", "limit": { "context": 1000000, "output": ${ANSWER_TOKENS:-16000} } } }
    }
  }
}
JSON
exec opencode run --pure --format json --title audit --agent audit --model server/model < /input/question.json
