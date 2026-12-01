#!/usr/bin/env bash
# Deploys HappyHeadlines as a Swarm stack (R-14). Used by the pipeline and runnable locally.
#
#   deploy/deploy.sh infra                  databases, caches, RabbitMQ
#   deploy/deploy.sh apps <sha>             apps on the GHCR images tagged <sha>, logs digests
#   deploy/deploy.sh all  <sha>             infra -> migrations -> apps
#
# Options:
#   --compose-dir <dir>   take the stack files from <dir> instead of the repo root. The rollback
#                         uses this to deploy a previous release with that release's own config.
#
# The pipeline runs infra, deploy/migrate.sh and apps as separate steps, so it can tell a failed
# migration (stop, R-13) from a failed app deploy (roll back, R-21).
set -euo pipefail
cd "$(dirname "$0")/.."

STACK="happyheadlines"
COMPOSE_DIR="."
# How long to wait for all services to have their replicas before we call the deploy failed.
CONVERGE_TIMEOUT="${CONVERGE_TIMEOUT:-240}"

COMMAND="${1:-}"; shift || true
SHA=""
if [ "$COMMAND" = "apps" ] || [ "$COMMAND" = "all" ]; then
    SHA="${1:?usage: deploy.sh $COMMAND <sha>}"; shift
fi
while [ $# -gt 0 ]; do
    case "$1" in
        --compose-dir) COMPOSE_DIR="$2"; shift 2 ;;
        *) echo "unknown option $1"; exit 2 ;;
    esac
done

deploy_infra() {
    echo "==> deploy infra (stack ${STACK}, files from ${COMPOSE_DIR})"
    DEPLOY_STARTED=$(( $(date +%s) - 5 ))
    docker stack deploy --detach=true -c "$COMPOSE_DIR/docker-compose.infra.yaml" "$STACK" >/dev/null
    wait_converged
}

deploy_apps() {
    echo "==> deploy apps ${SHA}"
    # Only rolling updates started by this deploy count in wait_converged (a few seconds of slack
    # for the daemon's clock, e.g. Docker Desktop's VM).
    DEPLOY_STARTED=$(( $(date +%s) - 5 ))
    # --with-registry-auth: hands the GHCR login to Swarm so the tasks can pull.
    # Both files: the stack is one unit, deploying only apps would remove the infra services.
    IMAGE_TAG="$SHA" docker stack deploy --detach=true --with-registry-auth \
        -c "$COMPOSE_DIR/docker-compose.infra.yaml" -c "$COMPOSE_DIR/docker-compose.yaml" "$STACK" >/dev/null
    local result=0
    wait_converged || result=1
    log_digests
    return "$result"
}

# Waits until every service has all its replicas and none is still updating.
# Not `stack deploy --detach=false`: that verifies one service at a time and waits the full
# update_config.monitor (30 s) for each, which takes minutes for a stack this size.
#
# Swarm's own rollback (update_config.failure_action: rollback) happens server side. When a
# rolling update fails - e.g. the new tasks never become healthy - Swarm puts the previous
# spec back and the service ends in rollback_completed. The old version then runs and a smoke
# test would pass, but this release did not ship, so that counts as a failed deploy.
# Only possible on an update: a fresh stack (the runner) has no previous spec to go back to.
wait_converged() {
    local waited=0 pending updating rolled_back since="${DEPLOY_STARTED:-0}"
    while :; do
        pending=$(docker stack services "$STACK" --format '{{.Name}} {{.Replicas}}' \
            | awk '{ split($2, r, "/"); if (r[1] != r[2]) print $1 "(" $2 ")" }' | tr '\n' ' ')

        # "<service> <state>" for rolling updates started by this deploy.
        local statuses
        statuses=$(docker stack services "$STACK" -q | xargs docker service inspect --format \
            '{{.Spec.Name}} {{if .UpdateStatus}}{{.UpdateStatus.State}} {{.UpdateStatus.StartedAt.Unix}}{{end}}' \
            | awk -v since="$since" 'NF == 3 && $3 >= since { print $1, $2 }')
        updating=$(echo "$statuses" | awk '$2 == "updating" || $2 == "rollback_started" { print $1 "[" $2 "]" }' | tr '\n' ' ')
        rolled_back=$(echo "$statuses" | awk '$2 ~ /^rollback_(completed|paused)$/ || $2 == "paused" { print $1 "[" $2 "]" }' | tr '\n' ' ')

        if [ -n "${rolled_back// /}" ]; then
            echo "!! Swarm rolled back automatically (failure_action: rollback): ${rolled_back}"
            echo "   the previous version of these services is running - this release did not ship"
            return 1
        fi
        if [ -z "${pending// /}" ] && [ -z "${updating// /}" ]; then
            echo "    converged after ${waited}s"
            return 0
        fi
        if [ "$waited" -ge "$CONVERGE_TIMEOUT" ]; then
            echo "!! not converged after ${CONVERGE_TIMEOUT}s: ${pending}${updating}"
            docker stack ps "$STACK" --filter desired-state=running \
                --format '    {{.Name}}  {{.CurrentState}}  {{.Error}}' | grep -v ' Running ' || true
            return 1
        fi
        if [ $((waited % 15)) -eq 0 ] && [ "$waited" -gt 0 ]; then
            echo "    waiting (${waited}s): ${pending}${updating}"
        fi
        sleep 5; waited=$((waited + 5))
    done
}

# The image each service runs, as Swarm pinned it: <repo>:<sha>@sha256:<manifest digest>.
# The digest is what `docker image inspect` shows under RepoDigests after a pull (R-24).
log_digests() {
    echo "==> running images"
    local lines
    lines=$(docker stack services "$STACK" --format '{{.Name}}' | sort | while read -r service; do
        image=$(docker service inspect "$service" --format '{{.Spec.TaskTemplate.ContainerSpec.Image}}')
        case "$image" in ghcr.io/*) printf '%-28s %s\n' "${service#"${STACK}"_}" "$image" ;; esac
    done)
    echo "$lines" | sed 's/^/    /'

    if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
        {
            echo "### Running images (${SHA:0:7})"
            echo '```'
            echo "$lines"
            echo '```'
        } >> "$GITHUB_STEP_SUMMARY"
    fi
}

case "$COMMAND" in
    infra) deploy_infra ;;
    apps)  deploy_apps ;;
    all)   deploy_infra; deploy/migrate.sh; deploy_apps ;;
    *)     echo "usage: deploy.sh infra | apps <sha> | all <sha> [--compose-dir <dir>]"; exit 2 ;;
esac
