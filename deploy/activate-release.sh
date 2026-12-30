#!/usr/bin/env bash
# Runs on the VPS as the deploy user, from the GitHub Action:
#   bash activate-release.sh <release-name>
# Creates the database on shared-postgres the first time, points ./current at the new release,
# recreates the container, checks the site answers, and rolls back if it doesn't.
set -euo pipefail
RELEASE="${1:?release name}"
APP_DIR="${APP_DIR:-/opt/apps/resort}"
PG_CONTAINER="${PG_CONTAINER:-shared-postgres}"
PORT="${RESORT_PORT:-5080}"
cd "$APP_DIR"

NEW="releases/$RELEASE"
[[ -f "$NEW/GodValley.Web.dll" ]] || { echo "Release $NEW is missing GodValley.Web.dll" >&2; exit 1; }
[[ -f resort.env ]] || { echo "resort.env is missing" >&2; exit 1; }
mkdir -p data/uploads data/keys data/chat

# Run the container as this user so it can write data/.
cat > .env <<ENV
RESORT_UID=$(id -u)
RESORT_GID=$(id -g)
RESORT_PORT=$PORT
ENV

# Database: create the role and database once, through the Postgres container's local socket.
if [[ -n "${DB_NAME:-}" && -n "${DB_USER:-}" && -n "${DB_PASSWORD:-}" ]]; then
  PG_SUPER="$(docker exec "$PG_CONTAINER" sh -c 'echo "${POSTGRES_USER:-postgres}"' </dev/null)"
  # No -i and stdin from /dev/null: this script itself arrives on stdin.
  psql_super() { docker exec "$PG_CONTAINER" psql -v ON_ERROR_STOP=1 -U "$PG_SUPER" -d postgres -tA "$@" </dev/null; }
  if [[ "$(psql_super -c "SELECT 1 FROM pg_roles WHERE rolname='$DB_USER'")" != "1" ]]; then
    echo "==> Creating database role $DB_USER"
    psql_super -c "CREATE ROLE \"$DB_USER\" LOGIN PASSWORD '${DB_PASSWORD//\'/\'\'}';"
  fi
  if [[ "$(psql_super -c "SELECT 1 FROM pg_database WHERE datname='$DB_NAME'")" != "1" ]]; then
    echo "==> Creating database $DB_NAME"
    psql_super -c "CREATE DATABASE \"$DB_NAME\" OWNER \"$DB_USER\";"
  fi
fi

PREVIOUS="$(readlink current 2>/dev/null || true)"
ln -sfn "$NEW" current.tmp && mv -Tf current.tmp current
docker compose pull -q resort </dev/null
docker compose up -d --force-recreate --remove-orphans </dev/null

echo "Waiting for the site to answer..."
for _ in $(seq 1 40); do
  if curl -fsS -o /dev/null -H 'X-Forwarded-Proto: https' "http://127.0.0.1:$PORT/"; then
    echo "Release $RELEASE is live."
    ls -1dt releases/*/ | tail -n +6 | xargs -r rm -rf
    exit 0
  fi
  sleep 3
done

echo "!! The site did not come up. Recent log:" >&2
# `logs --tail` can hang on this server; read the log with a time limit and cut it here instead.
(timeout 20 docker compose logs --no-color resort </dev/null 2>&1 | tail -n 60) >&2 || true
if [[ -n "$PREVIOUS" && -d "$PREVIOUS" && "$PREVIOUS" != "$NEW" ]]; then
  echo "Rolling back to $PREVIOUS" >&2
  ln -sfn "$PREVIOUS" current.tmp && mv -Tf current.tmp current
  docker compose up -d --force-recreate </dev/null
fi
exit 1
