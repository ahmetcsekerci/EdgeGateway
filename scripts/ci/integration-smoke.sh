#!/usr/bin/env bash
set -euo pipefail

export HA_ENABLED=false
export JWT_SECRET="ci-only-secret-please-change-0123456789-abcdefghijklmnopqrstuvwxyz"
export JWT_USERNAME="ci-admin"
export JWT_PASSWORD="ci-password-not-for-production"
export ASPNETCORE_ENVIRONMENT="Development"

cleanup() {
  docker compose down -v --remove-orphans >/dev/null 2>&1 || true
}
trap cleanup EXIT

cleanup

echo "Starting simulator, broker, gateway and HA router..."
docker compose up -d --build plant-simulator edge-gateway edge-ha-router

wait_http() {
  local url="$1"
  local attempts="${2:-90}"
  for ((i=1; i<=attempts; i++)); do
    if curl --fail --silent --show-error "$url" >/dev/null 2>&1; then
      return 0
    fi
    sleep 2
  done
  echo "Timed out waiting for $url" >&2
  docker compose ps >&2 || true
  docker compose logs --no-color --tail=200 edge-gateway plant-simulator mosquitto edge-ha-router >&2 || true
  return 1
}

wait_tcp() {
  local host="$1"
  local port="$2"
  for _ in $(seq 1 60); do
    if nc -z "$host" "$port"; then
      return 0
    fi
    sleep 1
  done
  echo "Timed out waiting for TCP ${host}:${port}" >&2
  return 1
}

# Both protocol servers are published by docker-compose.override.yml.
wait_tcp 127.0.0.1 50000
wait_tcp 127.0.0.1 5020
wait_http http://127.0.0.1:8080/health/ready || wait_http http://127.0.0.1:8080/ready

# Verify the broker can perform an actual publish/subscribe round trip.
docker compose exec -T mosquitto sh -ec '
  rm -f /tmp/edge-ci-message
  mosquitto_sub -h 127.0.0.1 -t edgegateway/ci/smoke -C 1 -W 10 > /tmp/edge-ci-message &
  pid=$!
  sleep 1
  mosquitto_pub -h 127.0.0.1 -t edgegateway/ci/smoke -m edgegateway-ci-ok
  wait "$pid"
  grep -qx edgegateway-ci-ok /tmp/edge-ci-message
'

# End-to-end assertion: at least one simulator value has traversed a protocol
# adapter, ingestion pipeline and current-state monitoring API.
for _ in $(seq 1 60); do
  snapshots="$(curl --fail --silent http://127.0.0.1:8080/api/monitoring/snapshots || true)"
  if SNAPSHOTS="$snapshots" python3 - <<'PY'
import json, os, sys
raw = os.environ.get("SNAPSHOTS", "")
try:
    data = json.loads(raw)
except Exception:
    sys.exit(1)
if isinstance(data, dict):
    data = data.get("items") or data.get("snapshots") or []
if not isinstance(data, list) or len(data) == 0:
    sys.exit(1)
valid = 0
for item in data:
    if isinstance(item, dict) and any(k in item for k in ("tagId", "TagId")) and any(k in item for k in ("value", "Value")):
        valid += 1
sys.exit(0 if valid > 0 else 1)
PY
  then
    echo "Integration smoke succeeded with live telemetry."
    exit 0
  fi
  sleep 2
done

echo "Gateway became ready but no live telemetry reached the monitoring API." >&2
docker compose ps >&2 || true
docker compose logs --no-color --tail=250 edge-gateway plant-simulator mosquitto >&2 || true
exit 1
