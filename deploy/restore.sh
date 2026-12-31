#!/usr/bin/env bash
# Puts a backup back. The Host has to be stopped. Existing data is replaced only with --replace.
# Usage: restore.sh <backup> [--replace]
set -euo pipefail
source=$(cd "${1:?Usage: restore.sh <backup> [--replace]}" && pwd)
cd "$(dirname "$0")"

(cd "$source" && openssl dgst -sha256 -r database.dump artifacts.tar image | cmp -s - checksums) || {
  echo "The backup is damaged or not complete." >&2
  exit 1
}
if [[ -n "$(docker compose --profile "*" ps --quiet --status running host worker)" ]]; then
  echo "The Host is running. Stop it first: docker compose stop host worker portal" >&2
  exit 1
fi

if docker compose config --services | grep -qx postgres; then
  docker compose up --detach --wait postgres
fi

run() { docker compose --progress quiet run --rm --no-deps -T "$@"; }
schemas=$(run tools schemas < /dev/null)
if [[ "$schemas" != 0 && "${2:-}" != --replace ]]; then
  echo "The database is not empty. To replace its content add --replace." >&2
  exit 1
fi

# Files are named after their content: what is already there is the same.
run --entrypoint tar host -C /data/artifacts -xf - < "$source/artifacts.tar"
run tools load < "$source/database.dump"
echo "Restored. It was made by $(cat "$source/image"). Start: docker compose up --detach --wait"
