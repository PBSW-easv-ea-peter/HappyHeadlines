#!/usr/bin/env bash
# Spm 1 / R-10 - what happens when ArticleService is down?
#   sync:  the caller gets 503 straight away, nothing is stored, the caller must retry
#   async: the caller gets 202, the articles wait in RabbitMQ and are stored when it is back
# Material for part 3: availability vs complexity.
#
#   demo/spm1-outage.sh [articles per variant]      default 5
set -euo pipefail
source "$(dirname "$0")/lib/common.sh"

COUNT="${1:-5}"
RUN="outage-$(date +%Y%m%dT%H%M%S)"
QUEUE="article_service.published_articles"

queue_depth() {
    "${COMPOSE[@]}" exec -T rabbitmq rabbitmqctl -q list_queues name messages 2>/dev/null \
        | tr -d '\r' | awk -v q="$QUEUE" '$1 == q { print $2 }'
}

stored() {
    psql_articles_eu -c "select count(*) from articles where title like 'loadtest ${RUN}-async #%';" | tr -d '\r'
}

# publish <ids file> <from line> <count>
publish() {
    local file="$1" from="$2" count="$3" id code
    sed -n "${from},$((from + count - 1))p" "$file" | while read -r id; do
        code=$(hh_curl -o /dev/null -w '%{http_code}' -X POST "http://publishservice:8084/api/v1/publish-draft/${id}")
        case "$code" in
            201|202) colour="$GREEN" ;;
            *)       colour="$RED" ;;
        esac
        info "publish ${id:0:8}...  ->  ${colour}${code}${RESET}"
    done
}

banner "Spm 1: ArticleService outage   ${COUNT} articles per variant"
start_stack 0
seed_drafts "$COUNT" "${RUN}-sync"
seed_drafts "$COUNT" "${RUN}-async"

banner "Stopping ArticleService"
"${COMPOSE[@]}" stop articleservice >/dev/null 2>&1
info "articleservice stopped"

banner "SYNC publish while ArticleService is down"
set_mode sync
publish "loadtest/out/${RUN}-sync-ids.txt" 1 "$COUNT"

banner "ASYNC publish while ArticleService is down"
set_mode async
publish "loadtest/out/${RUN}-async-ids.txt" 1 "$COUNT"
info "messages waiting in ${QUEUE}: ${BOLD}$(queue_depth)${RESET}   articles stored: $(stored)"

banner "Starting ArticleService again"
"${COMPOSE[@]}" start articleservice >/dev/null 2>&1
for _ in $(seq 1 60); do
    depth="$(queue_depth)"; count="$(stored)"
    info "queue: ${BOLD}${depth:-?}${RESET}   stored: ${BOLD}${count}/${COUNT}${RESET}"
    [ "${depth:-1}" = "0" ] && [ "$count" -ge "$COUNT" ] && break
    sleep 2
done

banner "Sync drafts are still Approved - the caller has to publish them again"
set_mode sync
publish "loadtest/out/${RUN}-sync-ids.txt" 1 "$COUNT"
set_mode async
