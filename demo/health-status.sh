#!/usr/bin/env bash
# Shows liveness and readiness of every backend service as a table (R-01).
#
#   demo/health-status.sh              one snapshot
#   demo/health-status.sh --watch [s]  refresh every s seconds (default 2), Ctrl+C to stop
#
# Only needs Docker and bash (Git Bash on Windows): the checks run in a curl container on the
# app network, so no ports or local curl are needed.
#   HH_NETWORK  app network (default happyheadlines-dev)
#   SERVICES    "host:port host:port ..." to override the service list
set -euo pipefail
cd "$(dirname "$0")/.."

NETWORK="${HH_NETWORK:-happyheadlines-dev}"
IMAGE="curlimages/curl:8.11.1"

snapshot() {
    # The script is piped in on stdin, so no volume mount (and no Git Bash path conversion).
    docker run --rm -i --network "$NETWORK" -e SERVICES --entrypoint sh "$IMAGE" -s < demo/lib/health-table.sh
}

if [ "${1:-}" = "--watch" ]; then
    interval="${2:-2}"
    while true; do
        output="$(snapshot)"
        printf '\033[2J\033[H%s\n' "$output"
        sleep "$interval"
    done
else
    snapshot
fi
