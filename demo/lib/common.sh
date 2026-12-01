#!/usr/bin/env bash
# Shared helpers for the demo scripts. Sourced, not run. Only needs Docker and bash
# (Git Bash on Windows): curl, psql and k6 all run in containers.
#
#   GHCR_TAG   run dev on GHCR images with this commit SHA instead of local builds (R-24)

DEMO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$DEMO_ROOT"

NETWORK="happyheadlines-dev"
CURL_IMAGE="curlimages/curl:8.11.1"
K6_IMAGE="grafana/k6:1.0.0"

# Git Bash rewrites /paths in arguments; hand Docker a Windows path and switch that off.
export MSYS_NO_PATHCONV=1
host_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else echo "$1"; fi
}

COMPOSE=(docker compose -f docker-compose.dev.yaml)
if [ -n "${GHCR_TAG:-}" ]; then
    export IMAGE_TAG="$GHCR_TAG"
    COMPOSE+=(-f docker-compose.ghcr.yaml)
    IMAGE_SOURCE="ghcr:${GHCR_TAG:0:7}"
else
    IMAGE_SOURCE="local build"
fi

COMMIT="$(git rev-parse --short HEAD 2>/dev/null || echo unknown)"
git diff --quiet HEAD 2>/dev/null || COMMIT="${COMMIT}-dirty"

# ── Output ──────────────────────────────────────────────────────────────────

BOLD=$'\033[1m'; CYAN=$'\033[1;36m'; GREEN=$'\033[32m'; YELLOW=$'\033[33m'; RED=$'\033[31m'; RESET=$'\033[0m'

# A heading that stands out in a silent video, with the time so cuts are easy to follow.
banner() {
    printf '\n%s━━ %s ━━%s  %s\n' "$CYAN" "$*" "$RESET" "$(date +%H:%M:%S)"
}

info() {
    printf '   %s\n' "$*"
}

# ── Services ────────────────────────────────────────────────────────────────

# curl inside the app network, so no published ports or local curl are needed.
hh_curl() {
    docker run --rm --network "$NETWORK" "$CURL_IMAGE" -s "$@"
}

set_mode() {
    local response
    response=$(hh_curl -X PUT "http://publishservice:8084/admin/publish-mode/$1")
    info "publish mode -> ${BOLD}$1${RESET}   ${response}"
}

# Starts (or updates) the dev stack and waits until every container is healthy.
# ARTICLE_WRITE_DELAY_MS is read by docker-compose.dev.yaml (R-08).
start_stack() {
    local delay="$1"
    info "images: ${IMAGE_SOURCE}   commit: ${COMMIT}   write delay: ${delay} ms"
    ARTICLE_WRITE_DELAY_MS="$delay" "${COMPOSE[@]}" up -d --wait --quiet-pull >/dev/null 2>&1 \
        || { echo "${RED}stack did not become healthy - see docker compose ps${RESET}"; exit 1; }
    info "stack is up and healthy"
}

# ── Data ────────────────────────────────────────────────────────────────────

psql_drafts() {
    "${COMPOSE[@]}" exec -T draftdb psql -U postgres -d drafts -qAt -v ON_ERROR_STOP=1 "$@"
}

psql_articles_eu() {
    "${COMPOSE[@]}" exec -T articledb-eu psql -U postgres -d articles -qAt -v ON_ERROR_STOP=1 "$@"
}

# seed_drafts <n> <batch>: n approved drafts, ids written to loadtest/out/<batch>-ids.txt
seed_drafts() {
    local n="$1" batch="$2"
    mkdir -p loadtest/out
    psql_drafts -v n="$n" -v batch="$batch" < loadtest/seed-drafts.sql | tr -d '\r' > "loadtest/out/${batch}-ids.txt"
    info "seeded $(wc -l < "loadtest/out/${batch}-ids.txt" | tr -d ' ') approved drafts (batch ${batch})"
}

# e2e <batch>: prints stored|e2e_p50|e2e_p95|span_ms
e2e() {
    psql_articles_eu -v batch="$1" < loadtest/e2e.sql | tr -d '\r'
}

# wait_stored <batch> <n> [timeout s]: waits until n articles of the batch are stored.
# For async this is the queue draining after k6 has already finished.
wait_stored() {
    local batch="$1" n="$2" timeout="${3:-300}" stored=0 waited=0
    while [ "$waited" -lt "$timeout" ]; do
        stored=$(e2e "$batch" | cut -d'|' -f1)
        [ "$stored" -ge "$n" ] && break
        info "stored ${stored}/${n} - waiting for the queue to drain"
        sleep 2
        waited=$((waited + 2))
    done
    info "stored ${stored}/${n}"
}

# ── k6 ──────────────────────────────────────────────────────────────────────

# run_k6 <result name> <ids file> [extra -e KEY=VALUE ...]
run_k6() {
    local name="$1" ids="$2"; shift 2
    mkdir -p loadtest/results
    local user=()
    # On Linux the k6 user can't write to a bind mount owned by you; Docker Desktop doesn't care.
    case "$(uname -s)" in Linux*) user=(--user "$(id -u):$(id -g)") ;; esac

    docker run --rm "${user[@]}" --network "$NETWORK" \
        -v "$(host_path "$DEMO_ROOT/loadtest"):/loadtest" \
        "$K6_IMAGE" run --quiet \
        -e IDS_FILE="/loadtest/out/$(basename "$ids")" \
        -e RESULT_NAME="$name" \
        "$@" /loadtest/publish.js
}

# k6_row <result name>: the one-line result written by publish.js handleSummary
# requests|duration_s|throughput|failures|conflicts|sync_n|sync_p50|sync_p95|async_n|async_p50|async_p95
k6_row() {
    tr -d '\r\n' < "loadtest/results/$1.row"
}
