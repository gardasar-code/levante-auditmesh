#!/usr/bin/env bash
# The result of the whole CI run. A failed or cancelled job fails it. A skipped job is accepted only when the scope job
# succeeded and said that the code did not change, and it is printed as not applicable, never as passed.
# Usage: RESULTS='{"job":{"result":"success"}}' CODE=true build/ci-gate.sh
set -euo pipefail

scope=$(jq -r '.changes.result' <<< "$RESULTS")
failed=0
while IFS=$'\t' read -r job result; do
  case "$result" in
    success) echo "passed          $job" ;;
    skipped)
      if [[ "$scope" == success && "${CODE:-}" == false ]]; then
        echo "not applicable  $job (documentation only)"
      else
        echo "SKIPPED         $job"
        failed=1
      fi ;;
    *) echo "FAILED          $job ($result)"; failed=1 ;;
  esac
done < <(jq -r 'to_entries[] | [.key, .value.result] | @tsv' <<< "$RESULTS")
exit "$failed"
