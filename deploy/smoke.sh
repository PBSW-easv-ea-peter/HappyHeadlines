#!/usr/bin/env bash
# Smoke test after a deploy (R-15): every backend service must answer 200 on /health/ready
# within the time limit. Degraded counts as ready (200) - a service that can keep working
# with one dependency down is not a failed release. Exits 1 if any service isn't ready.
#
#   HH_NETWORK     overlay network of the stack (default happyheadlines-prod)
#   SMOKE_TIMEOUT  seconds to wait for all services (default 120)
set -euo pipefail
cd "$(dirname "$0")/.."

NETWORK="${HH_NETWORK:-happyheadlines-prod}"
TIMEOUT="${SMOKE_TIMEOUT:-120}"
SERVICES="articleservice:8080 profanityservice:8081 commentservice:8082 draftservice:8083 publishservice:8084 newsletter-service:8086"

echo "==> smoke test: /health/ready on $(echo "$SERVICES" | wc -w | tr -d ' ') services (max ${TIMEOUT}s)"

# One container for the whole wait, so the loop doesn't start a container per probe.
set +e
docker run --rm --network "$NETWORK" -e SERVICES="$SERVICES" -e TIMEOUT="$TIMEOUT" \
    --entrypoint sh curlimages/curl:8.11.1 -c '
        waited=0
        while :; do
            pending=""
            for target in $SERVICES; do
                code=$(curl -s -o /dev/null -w "%{http_code}" --max-time 3 "http://$target/health/ready")
                [ "$code" = "200" ] || pending="$pending ${target%%:*}($code)"
            done
            [ -z "$pending" ] && { echo "    all services ready after ${waited}s"; exit 0; }
            [ "$waited" -ge "$TIMEOUT" ] && { echo "!! not ready after ${TIMEOUT}s:$pending"; exit 1; }
            sleep 5; waited=$((waited + 5))
        done'
result=$?
set -e

HH_NETWORK="$NETWORK" demo/health-status.sh || true

if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    if [ "$result" -eq 0 ]; then
        echo "### Smoke test: passed" >> "$GITHUB_STEP_SUMMARY"
    else
        echo "### Smoke test: FAILED" >> "$GITHUB_STEP_SUMMARY"
    fi
fi

exit "$result"
