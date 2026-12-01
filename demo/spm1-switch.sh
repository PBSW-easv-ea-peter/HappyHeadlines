#!/usr/bin/env bash
# Spm 1 / R-05 - switch from async to sync in the middle of a load test, without a restart.
# One k6 run at a fixed request rate; halfway through the flag is switched. The result shows
# both variants from the same run, because k6 reads the variant from every response.
#
#   demo/spm1-switch.sh [seconds] [requests/s]      defaults: 40 10
set -euo pipefail
source "$(dirname "$0")/lib/common.sh"

SECONDS_TOTAL="${1:-40}"
RATE="${2:-10}"
RUN="switch-$(date +%Y%m%dT%H%M%S)"
NEEDED=$(( SECONDS_TOTAL * RATE + RATE * 5 ))

banner "Spm 1: switch async -> sync during a load test   ${RATE} req/s for ${SECONDS_TOTAL}s"
start_stack 0
set_mode async
seed_drafts "$NEEDED" "$RUN"

banner "k6 running - mode is ASYNC"
run_k6 "$RUN" "loadtest/out/${RUN}-ids.txt" -e MODE=rate -e RATE="$RATE" -e DURATION="${SECONDS_TOTAL}s" -e VUS=20 &
K6_PID=$!

sleep $(( SECONDS_TOTAL / 2 ))
banner "Switching to SYNC - no restart"
set_mode sync

wait "$K6_PID"
banner "Both variants measured in the same run (see Sync / Async rows above)"
set_mode async
