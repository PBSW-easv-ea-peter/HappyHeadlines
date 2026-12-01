#!/usr/bin/env bash
# Runs the Flyway migrations against the prod databases (R-13, D7).
#
# Migrations are a deploy step, not services in the stack: Swarm ignores depends_on and
# restarts containers that exit, so a one-shot Flyway service would run in a loop.
# Run after `docker stack deploy -c docker-compose.infra.yaml` and before the apps are deployed.
# Stops at the first database that fails, with a non-zero exit code, so the pipeline stops too.
#
#   HH_NETWORK  overlay network of the stack (default happyheadlines-prod)
set -euo pipefail
cd "$(dirname "$0")/.."

NETWORK="${HH_NETWORK:-happyheadlines-prod}"
FLYWAY_IMAGE="flyway/flyway:10-alpine"
ARTICLE_SHARDS="eu na sa au as an af global"

# Git Bash rewrites /paths in arguments; hand Docker a Windows path and switch that off.
export MSYS_NO_PATHCONV=1
host_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else echo "$1"; fi
}

# json_value <key> <file>: value of a top-level scalar, without quotes. Never fails (set -e).
json_value() {
    sed -n "s/^ *\"$1\" *: *\"\{0,1\}\([^\",]*\)\"\{0,1\},\{0,1\} *$/\1/p" "$2" | head -n1 || true
}

# migrate <label> <jdbc url> <migrations folder>
migrate() {
    local label="$1" url="$2" folder="$3" log
    log=$(mktemp)
    echo "==> migrate ${label}"
    docker run --rm --network "$NETWORK" \
        -v "$(host_path "$PWD/database/migrations/$folder"):/flyway/sql:ro" \
        -e FLYWAY_URL="$url" \
        -e FLYWAY_USER=postgres \
        -e FLYWAY_PASSWORD=Postgres1234 \
        -e FLYWAY_LOCATIONS=filesystem:/flyway/sql \
        -e FLYWAY_CONNECT_RETRIES=30 \
        "$FLYWAY_IMAGE" -outputType=json migrate >"$log" 2>&1 \
        || { echo "!! migration FAILED for ${label}"; cat "$log"; rm -f "$log"; exit 1; }

    # One line per database: how many migrations ran and the schema version before -> after.
    # Flyway pretty-prints its JSON ("key" : value); target is null when nothing ran.
    local executed from to
    executed=$(json_value migrationsExecuted "$log")
    from=$(json_value initialSchemaVersion "$log")
    to=$(json_value targetSchemaVersion "$log")
    [ "$from" = "null" ] && from="empty"
    [ "$to" = "null" ] && to="$from"
    echo "    ok: ${executed:-?} migration(s) applied, schema version ${from} -> ${to}"
    rm -f "$log"
}

for shard in $ARTICLE_SHARDS; do
    migrate "articledb-${shard}" "jdbc:postgresql://articledb-${shard}:5432/articles" article
done
migrate "draftdb" "jdbc:postgresql://draftdb:5432/drafts" draft

echo "==> all migrations applied"
