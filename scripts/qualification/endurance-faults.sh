#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Usage: endurance-faults.sh --hours N [--interval SECONDS] [--plan]

Runs the endurance monitor against an explicitly selected Compose project and
injects bounded recovery events. Execution requires:
  COMPOSE_PROJECT_NAME=<intended-project>
  ENDURANCE_FAULT_INJECTION=I_UNDERSTAND
  SOAK_USERNAME / SOAK_PASSWORD

Optional:
  SOAK_BASE_URL=http://127.0.0.1:8080
  ENDURANCE_DISK_FILL_MIB=256   (1..1024, default 256)
  ENDURANCE_MAX_RTO_SECONDS=180 (default 180)
EOF
}

hours=""
interval=60
plan_only=false
while (($#)); do
  case "$1" in
    --hours) hours="${2:?missing hours}"; shift 2 ;;
    --interval) interval="${2:?missing interval}"; shift 2 ;;
    --plan) plan_only=true; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; usage >&2; exit 2 ;;
  esac
done

python3 - "$hours" "$interval" <<'PY'
import sys
try:
    hours=float(sys.argv[1]); interval=float(sys.argv[2])
except (ValueError, IndexError):
    raise SystemExit("--hours and --interval must be numeric")
if hours <= 0 or interval < 5:
    raise SystemExit("--hours must be >0 and --interval must be >=5")
PY

duration_seconds="$(python3 - "$hours" <<'PY'
import sys
print(max(1, round(float(sys.argv[1]) * 3600)))
PY
)"
minimum_success_ratio="$(python3 - "$duration_seconds" "$interval" <<'PY'
import sys
samples=max(1, float(sys.argv[1])/float(sys.argv[2]))
# Five scheduled events may each overlap one observation; keep one extra sample
# as jitter budget while tightening naturally from the 2h to the 72h tier.
print(f"{max(0.95, 1-(6/samples)):.6f}")
PY
)"
disk_fill_mib="${ENDURANCE_DISK_FILL_MIB:-256}"
max_rto="${ENDURANCE_MAX_RTO_SECONDS:-180}"
if ! [[ "$disk_fill_mib" =~ ^[0-9]+$ ]] || ((disk_fill_mib < 1 || disk_fill_mib > 1024)); then
  echo "ENDURANCE_DISK_FILL_MIB must be between 1 and 1024." >&2; exit 2
fi
if ! [[ "$max_rto" =~ ^[0-9]+$ ]] || ((max_rto < 10 || max_rto > 900)); then
  echo "ENDURANCE_MAX_RTO_SECONDS must be between 10 and 900." >&2; exit 2
fi

declare -a event_names=(simulator_restart broker_restart gateway_sigkill disk_pressure power_cycle)
declare -a event_percent=(10 25 45 65 80)

echo "Endurance fault plan (${hours}h / ${duration_seconds}s):"
for i in "${!event_names[@]}"; do
  at=$((duration_seconds * event_percent[i] / 100))
  printf '  +%ss (%s%%): %s\n' "$at" "${event_percent[i]}" "${event_names[i]}"
done
if $plan_only; then exit 0; fi

if [[ -z "${COMPOSE_PROJECT_NAME:-}" ]]; then
  echo "COMPOSE_PROJECT_NAME must explicitly identify the intended qualification stack." >&2; exit 2
fi
if [[ "${ENDURANCE_FAULT_INJECTION:-}" != "I_UNDERSTAND" ]]; then
  echo "Set ENDURANCE_FAULT_INJECTION=I_UNDERSTAND to authorize fault injection." >&2; exit 2
fi
if [[ -z "${SOAK_USERNAME:-}" || -z "${SOAK_PASSWORD:-}" ]]; then
  echo "SOAK_USERNAME and SOAK_PASSWORD are required." >&2; exit 2
fi

base_url="${SOAK_BASE_URL:-http://127.0.0.1:8080}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
evidence_dir="docs/operations/qualification/local/endurance/${stamp}"
mkdir -p "$evidence_dir"
events="$evidence_dir/events.ndjson"
monitor_log="$evidence_dir/monitor.log"
monitor_pid=""
disk_file="/data/.edgegateway-endurance-pressure.bin"

cleanup() {
  docker compose exec -T edge-gateway rm -f "$disk_file" >/dev/null 2>&1 || true
  if [[ -n "$monitor_pid" ]]; then kill "$monitor_pid" >/dev/null 2>&1 || true; fi
}
trap cleanup EXIT INT TERM

record_event() {
  python3 - "$events" "$1" "$2" "$3" <<'PY'
import datetime,json,sys
path,name,result,rto=sys.argv[1:]
with open(path,"a") as f:
    f.write(json.dumps({"atUtc":datetime.datetime.now(datetime.timezone.utc).isoformat(),"event":name,"result":result,"rtoSeconds":float(rto)})+"\n")
PY
}

wait_ready() {
  local started now elapsed
  started="$(date +%s)"
  while true; do
    if curl --fail --silent "$base_url/health/ready" >/dev/null 2>&1; then
      now="$(date +%s)"; echo $((now-started)); return 0
    fi
    now="$(date +%s)"
    if ((now-started >= max_rto)); then return 1; fi
    sleep 2
  done
}

inject() {
  local name="$1" rto
  case "$name" in
    simulator_restart) docker compose restart plant-simulator >/dev/null ;;
    broker_restart) docker compose restart mosquitto >/dev/null ;;
    gateway_sigkill) docker compose kill --signal SIGKILL edge-gateway >/dev/null; docker compose start edge-gateway >/dev/null ;;
    disk_pressure)
      docker compose exec -T edge-gateway sh -c "dd if=/dev/zero of='$disk_file' bs=1M count='$disk_fill_mib' conv=fsync >/dev/null 2>&1"
      docker compose exec -T edge-gateway rm -f "$disk_file" >/dev/null
      ;;
    power_cycle) docker compose kill >/dev/null; docker compose up -d >/dev/null ;;
  esac
  if rto="$(wait_ready)"; then record_event "$name" PASS "$rto"; else record_event "$name" FAIL "$max_rto"; return 1; fi
}

python3 scripts/qualification/soak-monitor.py --hours "$hours" --interval "$interval" \
  --base-url "$base_url" --output-dir "$evidence_dir" --max-consecutive-failures 2 \
  --min-success-ratio "$minimum_success_ratio" \
  >"$monitor_log" 2>&1 &
monitor_pid=$!
started="$(date +%s)"
for i in "${!event_names[@]}"; do
  target=$((started + duration_seconds * event_percent[i] / 100))
  while (( $(date +%s) < target )); do
    if ! kill -0 "$monitor_pid" >/dev/null 2>&1; then
      wait "$monitor_pid" || true
      echo "Endurance monitor exited before the fault schedule completed; see $monitor_log" >&2
      exit 1
    fi
    sleep 2
  done
  inject "${event_names[i]}"
done
wait "$monitor_pid"
monitor_pid=""

python3 - "$evidence_dir/summary.json" "$events" "$max_rto" <<'PY'
import json,sys
summary=json.load(open(sys.argv[1])); events=[json.loads(x) for x in open(sys.argv[2]) if x.strip()]
assert len(events)==5, events
assert all(x["result"]=="PASS" and x["rtoSeconds"] <= float(sys.argv[3]) for x in events), events
assert summary["pass"] is True, summary
print(json.dumps({"pass":True,"classification":summary["classification"],"events":events},indent=2))
PY

echo "Endurance fault qualification passed. Evidence: $evidence_dir"
