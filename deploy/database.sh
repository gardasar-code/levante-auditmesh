#!/bin/sh
# Runs inside the service "tools" for backup.sh and restore.sh.
set -eu
# The shell of the image has it.
# shellcheck disable=SC3040
set -o pipefail
PGPASSWORD=$(cat /run/secrets/database-password)
export PGPASSWORD

case "$1" in
  dump) exec pg_dump --format=custom --schema=auditmesh --schema=quartz ;;
  # Prints the number of schemas that a restore would replace.
  schemas) exec psql --no-psqlrc --tuples-only --no-align --command "SELECT count(*) FROM pg_namespace WHERE nspname IN ('auditmesh', 'quartz')" ;;
  # One transaction: without its last line nothing changes.
  load)
    {
      echo 'BEGIN; DROP SCHEMA IF EXISTS auditmesh CASCADE; DROP SCHEMA IF EXISTS quartz CASCADE;'
      pg_restore --no-owner --no-privileges --file=- && echo 'COMMIT;'
    } | psql --no-psqlrc --quiet --output=/dev/null --set=ON_ERROR_STOP=1 ;;
  *) echo "Unknown command: $1" >&2; exit 2 ;;
esac
