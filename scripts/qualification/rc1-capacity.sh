#!/usr/bin/env bash
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT_DIR="$ROOT/docs/operations/qualification/local/capacity/$STAMP"
LATEST="$ROOT/docs/operations/qualification/local/latest-capacity.md"
mkdir -p "$OUT_DIR"

PORT="$(python3 - <<'PY'
import socket
s=socket.socket(); s.bind(('127.0.0.1',0)); print(s.getsockname()[1]); s.close()
PY
)"
SECRET="$(python3 - <<'PY'
import secrets
print(secrets.token_urlsafe(32))
PY
)"

export E2E_PORT="$PORT"
export STABILITY_TEST_SECRET="$SECRET"
export CAPACITY_BASE_URL="http://127.0.0.1:$PORT"
export CAPACITY_OUTPUT="$OUT_DIR/capacity-profile.json"

HOST_PID=""
cleanup() {
  if [[ -n "$HOST_PID" ]] && kill -0 "$HOST_PID" 2>/dev/null; then
    kill "$HOST_PID" 2>/dev/null || true
    for _ in {1..20}; do
      kill -0 "$HOST_PID" 2>/dev/null || break
      sleep 0.25
    done
    kill -9 "$HOST_PID" 2>/dev/null || true
  fi
}
trap cleanup EXIT INT TERM

echo "==> Building and starting isolated Testing host on :$PORT"
# start-host.sh intentionally runs `npm run build` relative to its current working
# directory. Playwright normally launches it from frontend/, so the standalone
# capacity harness must preserve the same cwd instead of invoking it from repo root.
(
  cd "$ROOT/frontend" || exit 1
  exec bash e2e/start-host.sh
) >"$OUT_DIR/host.log" 2>&1 &
HOST_PID=$!

ready=0
for _ in {1..720}; do
  if curl -fsS --max-time 2 "http://127.0.0.1:$PORT/health/live" >/dev/null 2>&1; then
    ready=1
    break
  fi
  if ! kill -0 "$HOST_PID" 2>/dev/null; then
    echo "Host exited before liveness."
    tail -n 160 "$OUT_DIR/host.log" || true
    break
  fi
  sleep 0.5
done

if [[ $ready -ne 1 ]]; then
  cat > "$LATEST" <<EOF
# EdgeGateway RC1 capacity qualification

- Generated UTC: $STAMP
- Result: **FAIL**
- Reason: isolated Testing host did not reach liveness.
- Host log: docs/operations/qualification/local/capacity/$STAMP/host.log
EOF
  cat "$LATEST"
  exit 1
fi

echo "==> Running 5k / 20k / 50k measured profile"
python3 scripts/qualification/capacity-profile.py >"$OUT_DIR/capacity.log" 2>&1
PROFILE_STATUS=$?
cat "$OUT_DIR/capacity.log"

python3 - "$CAPACITY_OUTPUT" "$LATEST" "$STAMP" "$PROFILE_STATUS" <<'PY'
import json, pathlib, sys
profile_path=pathlib.Path(sys.argv[1]); report=pathlib.Path(sys.argv[2]); stamp=sys.argv[3]; code=int(sys.argv[4])
if not profile_path.exists():
    report.write_text(f"# EdgeGateway RC1 capacity qualification\n\n- Generated UTC: {stamp}\n- Result: **FAIL**\n- Reason: capacity profile did not produce JSON evidence.\n")
    raise SystemExit(0)
data=json.loads(profile_path.read_text())
lines=[
    "# EdgeGateway RC1 capacity qualification", "",
    f"- Generated UTC: {stamp}",
    f"- Result: **{'PASS' if data.get('pass') and code == 0 else 'FAIL'}**", "",
    "| Tags | Tag seed | Historian seed | `/api/tags` p95 | Series p95 | DB | Working set | Result |",
    "|---:|---:|---:|---:|---:|---:|---:|:---:|",
]
for tier in data['tiers']:
    f=tier['fixture']; tags=tier['tagList']; series=tier['historianSeries']
    lines.append(
        f"| {tier['tagCount']:,} | {f['tagSeedMilliseconds']/1000:.2f}s | {f['historianSeedMilliseconds']/1000:.2f}s | "
        f"{tags['p95Ms']:.0f} ms | {series['p95Ms']:.0f} ms | {f['databaseBytes']/1024/1024:.1f} MiB | "
        f"{f['workingSetBytes']/1024/1024:.1f} MiB | {'PASS' if tier['pass'] else 'FAIL'} |"
    )
lines += [
    "", "## Scope", "",
    "This profile exercises production `ITagRepository.BulkUpsertAsync`, production `ISqliteBatchWriter.WriteBatchAsync`, authenticated full tag-list reads, and representative historian-series reads.",
    "", "It does **not** claim 50k simultaneous protocol acquisition or SignalR update throughput. Those require target-hardware/load and soak qualification.",
    "", f"Raw evidence: `docs/operations/qualification/local/capacity/{stamp}/capacity-profile.json`",
]
report.write_text("\n".join(lines)+"\n")
PY

cleanup
HOST_PID=""
cat "$LATEST"
exit "$PROFILE_STATUS"
