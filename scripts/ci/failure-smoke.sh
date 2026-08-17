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

echo "Starting failure-engineering stack..."
docker compose up -d --build plant-simulator edge-gateway edge-ha-router

wait_http() {
  local url="$1" attempts="${2:-90}"
  for ((i=1; i<=attempts; i++)); do
    if curl --fail --silent "$url" >/dev/null 2>&1; then return 0; fi
    sleep 2
  done
  echo "Timed out waiting for $url" >&2
  return 1
}

wait_tcp() {
  local host="$1" port="$2"
  for _ in $(seq 1 60); do
    if nc -z "$host" "$port"; then return 0; fi
    sleep 1
  done
  echo "Timed out waiting for ${host}:${port}" >&2
  return 1
}

snapshot_hash() {
  curl --fail --silent -H "Authorization: Bearer ${EDGE_CI_TOKEN}" \
    http://127.0.0.1:8080/api/monitoring/snapshots \
    | python3 -c 'import hashlib,sys; print(hashlib.sha256(sys.stdin.buffer.read()).hexdigest())'
}

wait_for_telemetry_change() {
  local baseline="$1" attempts="${2:-60}"
  for ((i=1; i<=attempts; i++)); do
    local current
    current="$(snapshot_hash 2>/dev/null || true)"
    if [[ -n "$current" && "$current" != "$baseline" ]]; then return 0; fi
    sleep 2
  done
  echo "Telemetry did not resume/change after injected failure." >&2
  docker compose ps >&2 || true
  docker compose logs --no-color --tail=250 edge-gateway plant-simulator mosquitto >&2 || true
  return 1
}

wait_tcp 127.0.0.1 50000
wait_tcp 127.0.0.1 5020
wait_http http://127.0.0.1:8080/health/ready || wait_http http://127.0.0.1:8080/ready

# Authenticate once; the JWT remains valid across the gateway process restart below.
export EDGE_CI_TOKEN="$(curl --fail --silent -H 'Content-Type: application/json' \
  -d "{\"username\":\"${JWT_USERNAME}\",\"password\":\"${JWT_PASSWORD}\"}" \
  http://127.0.0.1:8080/api/auth/login | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])')"

# Establish a changing telemetry baseline.
baseline="$(snapshot_hash)"
wait_for_telemetry_change "$baseline"

# Device process loss/recovery: adapters must reconnect and samples must advance.
baseline="$(snapshot_hash)"
echo "Injecting plant simulator restart..."
docker compose restart plant-simulator
wait_tcp 127.0.0.1 50000
wait_tcp 127.0.0.1 5020
wait_for_telemetry_change "$baseline"

# Broker loss/recovery: MQTT publisher/subscriber must recover without gateway restart.
baseline="$(snapshot_hash)"
echo "Injecting MQTT broker restart..."
docker compose restart mosquitto
for _ in $(seq 1 60); do
  if docker compose exec -T mosquitto mosquitto_pub -h 127.0.0.1 -t edgegateway/ci/recovery -m ok >/dev/null 2>&1; then break; fi
  sleep 1
done
wait_for_telemetry_change "$baseline"

# Gateway process restart: durable configuration/database must survive, adapters
# restart and the telemetry pipeline must begin advancing again.
baseline="$(snapshot_hash)"
echo "Injecting gateway restart..."
docker compose restart edge-gateway
wait_http http://127.0.0.1:8080/health/ready || wait_http http://127.0.0.1:8080/ready
wait_for_telemetry_change "$baseline"

echo "Failure-engineering smoke passed: simulator, broker and gateway recovered."
