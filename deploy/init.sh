#!/usr/bin/env bash
# Prepares the directory of an installation: settings, secrets and the first access token. Changes nothing that exists.
# Usage: init.sh <version> [--executor]
set -euo pipefail

version=${1:?Usage: init.sh <version> [--executor]}
cd "$(dirname "$0")"
for path in .env config secrets; do
  if [[ -e "$path" ]]; then
    echo "$path already exists. This directory is prepared." >&2
    exit 1
  fi
done

secret() { openssl rand -hex 32; }
hash() { printf %s "$1" | openssl dgst -sha256 -r | cut -d' ' -f1; }

# Nobody else enters secrets/. The files inside have to be readable: the containers run as other users.
umask 022
mkdir -m 0700 secrets
mkdir -p secrets/sources secrets/context secrets/integrations secrets/agents config sources
token=$(secret)
executor_token=$(secret)
secret > secrets/database-password
openssl rand -base64 32 > secrets/session-key
printf '%s\n' "$executor_token" > secrets/executor-token

profiles=database
sandbox=
if [[ "${2:-}" == --executor ]]; then
  profiles=database,executor
  sandbox=',
  "Sandbox": { "Url": "http://executor:8080" }'
fi

group=$(stat -c %g /var/run/docker.sock 2>/dev/null || echo 0)
sed -e "s/^AUDITMESH_VERSION=.*/AUDITMESH_VERSION=$version/" -e "s/^COMPOSE_PROFILES=.*/COMPOSE_PROFILES=$profiles/" \
  -e "s/^#AUDITMESH_DOCKER_GROUP=.*/AUDITMESH_DOCKER_GROUP=$group/" example.env > .env

cat > config/host.json <<JSON
{
  "Access": {
    "Version": 1,
    "Tokens": [
      { "Name": "admin", "Role": "Admin", "Sha256": "$(hash "$token")", "Workspaces": [{ "Id": "main" }] }
    ]
  }$sandbox
}
JSON

cat > config/executor.json <<JSON
{
  "Executor": {
    "TokenSha256": "$(hash "$executor_token")"
  }
}
JSON

cat > config/auditmesh.yaml <<'YAML'
# What is audited. Every key: docs/operations/settings.md
schemaVersion: 1
workspaces:
  - id: main
    # Calls no model.
    provider: fake
    repositories:
      # The directory "example" in AUDITMESH_SOURCES.
      - id: example
        source: { kind: local, path: /sources/example }
YAML

echo "Prepared. The access token of the administrator, shown only now:"
echo
echo "  $token"
echo
echo "Next: describe your repositories in config/auditmesh.yaml, then run: docker compose up --detach --wait"
