#!/usr/bin/env bash
# The Windows job has the default name "inspect". On a failed-job rerun
# GitHub may reuse a previous successful attempt within this same run.
set -euo pipefail
for ((i=0;i<120;i++)); do
  jobs=$(gh api "repos/${GITHUB_REPOSITORY}/actions/runs/${GITHUB_RUN_ID}/jobs?filter=latest&per_page=100")
  state=$(jq -er --arg sha "$GITHUB_SHA" '
    [.jobs[]|select(.name=="inspect" and .head_sha==$sha)] |
    if length==0 then "waiting" elif length!=1 then "ambiguous"
    elif .[0].status!="completed" then "waiting"
    else (.[0].conclusion // "unknown") end' <<<"$jobs")
  case "$state" in
    success) echo "Windows inventory and sensor checks passed for $GITHUB_SHA"; exit 0 ;;
    waiting) sleep 5 ;;
    *) echo "Windows inspection failed ($state)" >&2; exit 1 ;;
  esac
done
echo 'Timed out waiting for Windows inspection' >&2
exit 1
