#!/bin/sh
# One row per service: liveness, readiness and every check that isn't Healthy.
# Runs inside curlimages/curl on the app network - started by demo/health-status.sh.
# POSIX sh (busybox), no bash.

SERVICES="${SERVICES:-articleservice:8080 profanityservice:8081 commentservice:8082 draftservice:8083 publishservice:8084 newsletter-service:8086}"

GREEN=$(printf '\033[32m'); YELLOW=$(printf '\033[33m'); RED=$(printf '\033[31m')
BOLD=$(printf '\033[1m'); RESET=$(printf '\033[0m')

printf '%sHappyHeadlines health%s   %s\n\n' "$BOLD" "$RESET" "$(date '+%Y-%m-%d %H:%M:%S')"
printf '%s%-20s %-6s %-11s %s%s\n' "$BOLD" "SERVICE" "LIVE" "READY" "NOT HEALTHY" "$RESET"

for target in $SERVICES; do
    name=${target%%:*}

    live=$(curl -s -o /dev/null -w '%{http_code}' --max-time 2 "http://$target/health/live")
    if [ "$live" = "200" ]; then
        live_text="${GREEN}UP    ${RESET}"
    else
        live_text="${RED}DOWN  ${RESET}"
    fi

    # Body and status code in one call: body on the first line, code on the last.
    response=$(curl -s --max-time 4 -w '\n%{http_code}' "http://$target/health/ready")
    json=$(printf '%s\n' "$response" | head -n 1)
    status=$(printf '%s' "$json" | sed -n 's/^{"status":"\([A-Za-z]*\)".*/\1/p')

    case "$status" in
        Healthy)   ready_text="${GREEN}READY      ${RESET}" ;;
        Degraded)  ready_text="${YELLOW}DEGRADED   ${RESET}" ;;
        Unhealthy) ready_text="${RED}NOT READY  ${RESET}" ;;
        *)         ready_text="${RED}-          ${RESET}" ;;
    esac

    # {"checks":{"draftdb":"Unhealthy",...}} -> "draftdb=Unhealthy ..." for checks that aren't Healthy.
    failing=$(printf '%s' "$json" \
        | sed -n 's/.*"checks":{\(.*\)}}.*/\1/p' \
        | tr ',' '\n' | tr -d '"' | sed 's/:/=/' \
        | grep -v '=Healthy$' | tr '\n' ' ')

    printf '%-20s %s %s %s\n' "$name" "$live_text" "$ready_text" "$failing"
done
