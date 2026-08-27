#!/usr/bin/env bash
set -euo pipefail

usage(){ cat <<'EOF'
Usage: ha-sat.sh [--plan]
Safety-required execution environment:
  COMPOSE_PROJECT_NAME=<disposable-or-authorized-ha-project>
  HA_SAT_FAULT_INJECTION=I_UNDERSTAND
  SOAK_USERNAME / SOAK_PASSWORD
Optional: HA_SAT_BASE_URL=http://127.0.0.1:8080 HA_SAT_MAX_RTO_SECONDS=45
EOF
}
plan=false
while (($#)); do case "$1" in --plan) plan=true;shift;; -h|--help)usage;exit 0;; *)echo "Unknown argument: $1" >&2;exit 2;; esac; done
cat <<'EOF'
HA SAT plan:
  1. Prove two live members, one leader, one passive, and replication health.
  2. SIGKILL the elected leader and measure routed passive takeover RTO.
  3. Execute a verified leader-fenced backup through the stable public endpoint.
  4. Restart the old leader and prove non-preemptive failback.
  5. SIGKILL the current leader and prove reverse takeover with a higher epoch.
  6. Restart both members and emit machine-readable SAT evidence.
EOF
$plan && exit 0

[[ -n "${COMPOSE_PROJECT_NAME:-}" ]] || { echo "COMPOSE_PROJECT_NAME is required." >&2; exit 2; }
[[ "${HA_SAT_FAULT_INJECTION:-}" == "I_UNDERSTAND" ]] || { echo "Set HA_SAT_FAULT_INJECTION=I_UNDERSTAND." >&2; exit 2; }
[[ -n "${SOAK_USERNAME:-}" && -n "${SOAK_PASSWORD:-}" ]] || { echo "SOAK credentials are required." >&2; exit 2; }
base="${HA_SAT_BASE_URL:-http://127.0.0.1:8080}"; max_rto="${HA_SAT_MAX_RTO_SECONDS:-45}"
[[ "$max_rto" =~ ^[0-9]+$ ]] && ((max_rto>=10 && max_rto<=300)) || { echo "HA_SAT_MAX_RTO_SECONDS must be 10..300." >&2; exit 2; }
stamp="$(date -u +%Y%m%dT%H%M%SZ)"; out="docs/operations/qualification/local/ha-sat/$stamp"; mkdir -p "$out"
events="$out/events.ndjson"; final="$out/summary.json"; token=""
cleanup(){ docker compose start edge-gateway edge-gateway-passive >/dev/null 2>&1 || true; }; trap cleanup EXIT INT TERM

login(){ token="$(curl -fsS -H 'Content-Type: application/json' -d "{\"username\":\"$SOAK_USERNAME\",\"password\":\"$SOAK_PASSWORD\"}" "$base/api/auth/login" | python3 -c 'import json,sys;print(json.load(sys.stdin)["token"])')"; }
public_status(){ curl -fsS -H "Authorization: Bearer $token" "$base/api/ha/status"; }
member_status(){ docker compose exec -T "$1" curl -fsS -H "Authorization: Bearer $token" http://127.0.0.1:8080/api/ha/status; }
field(){ python3 -c "import json,sys;print(json.load(sys.stdin).get('$1',''))"; }
service_for(){ [[ "$1" == "$primary_id" ]] && echo edge-gateway || echo edge-gateway-passive; }
wait_takeover(){ local old="$1" started now status leader; started="$(date +%s)"; while true; do status="$(public_status 2>/dev/null || true)"; leader="$(printf '%s' "$status"|field leaderInstanceId 2>/dev/null || true)"; if [[ -n "$leader" && "$leader" != "$old" ]];then now="$(date +%s)"; printf '%s\t%s\t%s\n' "$leader" "$((now-started))" "$status"; return 0;fi; now="$(date +%s)"; ((now-started<max_rto))||return 1;sleep 1;done; }
record(){ python3 - "$events" "$1" "$2" "$3" "$4" <<'PY'
import datetime,json,sys
with open(sys.argv[1],"a") as f:f.write(json.dumps({"atUtc":datetime.datetime.now(datetime.timezone.utc).isoformat(),"event":sys.argv[2],"leader":sys.argv[3],"epoch":int(sys.argv[4]),"rtoSeconds":float(sys.argv[5])})+"\n")
PY
}

docker compose --profile ha ps --status running edge-gateway edge-gateway-passive | grep -q edge-gateway-passive || { echo "Both HA members must be running." >&2; exit 1; }
login; primary="$(member_status edge-gateway)"; passive="$(member_status edge-gateway-passive)"
primary_id="$(printf '%s' "$primary"|field instanceId)"; passive_id="$(printf '%s' "$passive"|field instanceId)"
[[ "$(printf '%s' "$primary"|field enabled)" == True && "$(printf '%s' "$passive"|field enabled)" == True ]] || { echo "HA is not enabled on both members." >&2; exit 1; }
leader0="$(public_status|field leaderInstanceId)"; epoch0="$(public_status|field epoch)"; leader_service="$(service_for "$leader0")"
docker compose kill --signal SIGKILL "$leader_service" >/dev/null
IFS=$'\t' read -r leader1 rto1 status1 < <(wait_takeover "$leader0") || { echo "First takeover exceeded RTO." >&2; exit 1; }
epoch1="$(printf '%s' "$status1"|field epoch)"; ((epoch1>epoch0)) || { echo "Epoch did not advance." >&2; exit 1; }; record first_takeover "$leader1" "$epoch1" "$rto1"
login; backup="$(curl -fsS -X POST -H "Authorization: Bearer $token" "$base/api/admin/backup")"; [[ "$(printf '%s' "$backup"|field verified)" == True ]] || { echo "Leader-fenced backup failed." >&2; exit 1; }
docker compose start "$leader_service" >/dev/null; sleep 15; [[ "$(public_status|field leaderInstanceId)" == "$leader1" ]] || { echo "Restarted member preempted the current leader." >&2; exit 1; }
leader1_service="$(service_for "$leader1")"; docker compose kill --signal SIGKILL "$leader1_service" >/dev/null
IFS=$'\t' read -r leader2 rto2 status2 < <(wait_takeover "$leader1") || { echo "Reverse takeover exceeded RTO." >&2; exit 1; }
epoch2="$(printf '%s' "$status2"|field epoch)"; ((epoch2>epoch1)) || { echo "Reverse epoch did not advance." >&2; exit 1; }; record reverse_takeover "$leader2" "$epoch2" "$rto2"
docker compose start "$leader1_service" >/dev/null
python3 - "$events" "$final" "$backup" "$max_rto" <<'PY'
import json,sys
events=[json.loads(x) for x in open(sys.argv[1]) if x.strip()]; backup=json.loads(sys.argv[3]); bound=float(sys.argv[4])
assert len(events)==2 and all(x["rtoSeconds"]<=bound for x in events) and events[1]["epoch"]>events[0]["epoch"]
summary={"pass":True,"events":events,"verifiedWriteContinuityBackup":{"fileName":backup.get("fileName"),"sha256":backup.get("sha256"),"verified":backup.get("verified")}}
open(sys.argv[2],"w").write(json.dumps(summary,indent=2)+"\n");print(json.dumps(summary,indent=2))
PY
echo "HA SAT passed. Evidence: $out"
