#!/usr/bin/env bash
# Pipeline rollback (R-21, D4): redeploys the last known good release and smoke-tests it again.
#
#   deploy/rollback.sh <failed sha>
#
# "Last known good" is the SHA of the latest successful run of this workflow - not simply the
# previous commit. Runs are named "deploy <sha>", so manual deploys of an older SHA (R-23)
# count with the SHA they actually deployed.
#
# The previous release is deployed as a whole: its images AND its own stack files, checked out
# into a worktree. A release is image + configuration; reusing the new stack files would carry
# a broken configuration (R-22) straight into the rollback.
#
# Migrations are NOT run: the database does not roll back. The previous images run against the
# schema the failed release already migrated - fine for expand-only changes (V6), not for
# changes like V3/V5. That is the rollback window's real limit (spm 6).
#
# Needs GH_TOKEN (actions: read) and a full clone (fetch-depth: 0).
set -euo pipefail
cd "$(dirname "$0")/.."

FAILED_SHA="${1:?usage: rollback.sh <failed sha>}"
WORKFLOW="${WORKFLOW:-demo-pipeline.yml}"
BRANCH="${BRANCH:-demo/spm1_5_6_12}"

summary() {
    echo "$*"
    if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then echo "$*" >> "$GITHUB_STEP_SUMMARY"; fi
}

echo "==> release ${FAILED_SHA:0:7} failed - looking for the last successful deploy"
PREVIOUS=$(gh run list --workflow "$WORKFLOW" --branch "$BRANCH" --status success --limit 30 \
        --json displayTitle --jq '.[].displayTitle' \
    | sed -n 's/^deploy \([0-9a-f]\{40\}\)$/\1/p' \
    | grep -v "^${FAILED_SHA}$" | head -n 1 || true)

if [ -z "$PREVIOUS" ]; then
    summary "### Rollback: no previous successful deploy - nothing to roll back to (no rollback window yet)"
    exit 1
fi

summary "### Rollback: ${FAILED_SHA:0:7} -> ${PREVIOUS:0:7} (last known good)"

WORKTREE="$(mktemp -d)/release-${PREVIOUS:0:7}"
git worktree add --detach "$WORKTREE" "$PREVIOUS" >/dev/null
echo "    stack files from ${PREVIOUS:0:7} checked out to ${WORKTREE}"
echo "    migrations are not rolled back - ${PREVIOUS:0:7} runs against the current schema"

deploy/deploy.sh apps "$PREVIOUS" --compose-dir "$WORKTREE"
deploy/smoke.sh

summary "### Rollback succeeded: ${PREVIOUS:0:7} is running. The release ${FAILED_SHA:0:7} still counts as failed."
