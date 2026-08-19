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

# Authenticate once and carry the same stateless JWT across gateway restarts.
export EDGE_CI_TOKEN="$(curl --fail --silent -H 'Content-Type: application/json' \
  -d "{\"username\":\"${JWT_USERNAME}\",\"password\":\"${JWT_PASSWORD}\"}" \
  http://127.0.0.1:8080/api/auth/login | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])')"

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

# Publish throughout MQTT's explicit discovery window, then exercise the same
# dynamic Connection -> discovery -> canonical import -> telemetry path as users.
docker compose exec -T mosquitto sh -ec '
  i=0
  while [ "$i" -lt 20 ]; do
    mosquitto_pub -h 127.0.0.1 -t edgegateway/ci/dynamic -m "$i"
    i=$((i+1)); sleep 1
  done
' &
publisher_pid=$!
python3 scripts/ci/commissioning-smoke.py
wait "$publisher_pid"

# Clean-install acceptance includes durable configuration and reconnect after a
# gateway process restart; the disposable Compose volume is intentionally kept.
docker compose restart edge-gateway
wait_http http://127.0.0.1:8080/health/live
python3 - <<'PY'
import json, os, time, urllib.request
base="http://127.0.0.1:8080/api"
token=os.environ["EDGE_CI_TOKEN"]
expected={"ci-opc-dynamic","ci-modbus-dynamic","ci-mqtt-dynamic"}

def request(method, path, body=None):
    data=None if body is None else json.dumps(body).encode()
    req=urllib.request.Request(
        base+path,
        data=data,
        method=method,
        headers={
            "Authorization":f"Bearer {token}",
            "Content-Type":"application/json",
        })
    with urllib.request.urlopen(req) as response:
        raw=response.read()
        return json.loads(raw) if raw else None

tags=request("GET", "/tags/")
bound={t.get("adapterInstance") for t in tags}
assert expected <= bound, (expected, bound)
deadline=time.time()+90
while time.time()<deadline:
    ready=set()
    for connection in expected:
        report=request("GET", f"/adapters/{connection}/commissioning")
        if report.get("ready"): ready.add(connection)
    if ready==expected: break
    time.sleep(2)
else: raise SystemExit(f"Persisted Connections did not recover: {ready}")

# The protocol commissioning scenario deliberately imports a few discovered tags.
# Remove only those CI-owned tags before the independent reviewed-XLSX scenario so
# canonical-path collision protection is not mistaken for an XLSX transport failure.
ci_tag_ids=[t.get("id") for t in tags
            if t.get("adapterInstance") in expected and t.get("id") is not None]
if ci_tag_ids:
    request("POST", "/tags/bulk-delete", {"ids":ci_tag_ids})
PY

# Canonical XLSX upload must cross Kestrel with synchronous request IO disabled.
token="${EDGE_CI_TOKEN}"
preview="$(curl --fail --silent -H "Authorization: Bearer $token" \
  -H 'Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' \
  --data-binary @docs/Plant_Tag_Master_Import.xlsx \
  http://127.0.0.1:8080/api/tag-engineering/imports/xlsx/preview)"
if grep -q 'Synchronous operations are disallowed' <<<"$preview"; then
  echo "XLSX preview attempted synchronous request IO" >&2; exit 1
fi
apply_body="$(PREVIEW="$preview" python3 -c 'import json,os; p=json.loads(os.environ["PREVIEW"]); assert p.get("canApply"), p; print(json.dumps({"plan":p,"reason":"Industrial clean-install XLSX smoke"}))')"
curl --fail --silent -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
  -d "$apply_body" http://127.0.0.1:8080/api/tag-engineering/imports/apply >/dev/null

# End-to-end assertion: at least one simulator value has traversed a protocol
# adapter, ingestion pipeline and current-state monitoring API.
telemetry_ready=0
for _ in $(seq 1 60); do
  snapshots="$(curl --fail --silent -H "Authorization: Bearer $token" \
    http://127.0.0.1:8080/api/monitoring/snapshots || true)"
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
    telemetry_ready=1
    break
  fi
  sleep 2
done

if [[ "$telemetry_ready" != "1" ]]; then
  echo "Gateway became ready but no live telemetry reached the monitoring API." >&2
  docker compose ps >&2 || true
  docker compose logs --no-color --tail=250 edge-gateway plant-simulator mosquitto >&2 || true
  exit 1
fi

echo "Base protocol/integration layer passed; entering RC brownfield lifecycle qualification..."

# Shadow migration persists project/mapping/reference evidence across a real gateway
# restart. Preserve its final JSON line for the controlled cutover rehearsal.
python3 scripts/ci/migration-shadow-smoke.py | tee /tmp/edge-migration-shadow.log
tail -n 1 /tmp/edge-migration-shadow.log > /tmp/edge-migration-shadow.json
python3 scripts/ci/cutover-rehearsal.py

# Portable package trust/preflight/staging must persist across restart, including
# tamper rejection and persistent signing identity.
python3 scripts/ci/config-package-smoke.py

# Queue a real restart-bound signed activation that reverts deliberate runtime drift;
# startup must commit it transactionally and preserve verified rollback evidence.
python3 scripts/ci/config-activation-smoke.py

# Finally prove verified-backup discovery, SQLite field-readiness evidence, security
# posture visibility and two-step dependency-aware retirement with audit history.
python3 scripts/ci/field-lifecycle-smoke.py

echo "RC runtime integration gate passed: protocols, migration, cutover, deployment activation, readiness and retirement are coherent."
