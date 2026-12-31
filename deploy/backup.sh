#!/usr/bin/env bash
# Saves the database and the evidence files. The installation can go on working. Settings and secrets are not included.
# Usage: backup.sh [directory]
set -euo pipefail
target=${1:-$(dirname "$0")/backups}
mkdir -p "$target"
target=$(cd "$target" && pwd)
cd "$(dirname "$0")"

umask 077
name=$(date -u +%Y%m%dT%H%M%SZ)
# It gets its name only when it is complete.
work=$(mktemp -d "$target/.incomplete-XXXXXX")
run() { docker compose --progress quiet run --rm --no-deps -T "$@"; }

# The database first: a file is written before the row that names it.
run tools dump < /dev/null > "$work/database.dump"
run --entrypoint tar host -C /data/artifacts -cf - . < /dev/null > "$work/artifacts.tar"
docker compose config --images host > "$work/image"
(cd "$work" && openssl dgst -sha256 -r database.dump artifacts.tar image > checksums)
mv "$work" "$target/$name"
echo "$target/$name"
