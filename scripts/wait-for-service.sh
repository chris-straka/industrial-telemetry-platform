#!/bin/sh
# Blocks until a Compose service meets a depends_on condition.
# Usage: wait-for-service.sh <service> <service_healthy|service_completed_successfully>
set -eu

service=$1
condition=$2
attempts=${WAIT_ATTEMPTS:-180}

container=$(docker compose ps -aq "$service")
[ -n "$container" ] || { echo "$service has no container" >&2; exit 1; }

while [ "$attempts" -gt 0 ]; do
    state=$(docker inspect -f '{{.State.Status}} {{.State.ExitCode}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' "$container")
    case "$condition:$state" in
        service_completed_successfully:"exited 0 "*) exit 0 ;;
        service_healthy:"running "*" healthy") exit 0 ;;
        *:"exited "*) echo "$service stopped early ($state)" >&2; exit 1 ;;
    esac
    attempts=$((attempts - 1))
    sleep 1
done

echo "$service never reached $condition ($state)" >&2
exit 1
