#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
PUBLISH="$(mktemp -d -t edgegateway-live-publish-XXXXXX)"
trap 'rm -rf "$PUBLISH"' EXIT
dotnet publish "$ROOT/src/EdgeGateway.Host/EdgeGateway.Host.csproj" -c Release \
  --disable-build-servers -p:EdgePublishReadyToRun=true -o "$PUBLISH" >/dev/null
values=()
for run in $(seq 1 10); do
  temp="$(mktemp -d -t edgegateway-live-run-XXXXXX)"
  port="$(python3 -c 'import socket;s=socket.socket();s.bind(("127.0.0.1",0));print(s.getsockname()[1]);s.close()')"
  marker="$temp/run-at"
  ASPNETCORE_ENVIRONMENT=Testing ASPNETCORE_URLS="http://127.0.0.1:$port" EDGE_DATA_PATH="$temp/data" \
  Sqlite__ConnectionString="Data Source=$temp/live.db" DataProtection__KeysPath="$temp/keys" \
  Reporting__ReportsDirectory="$temp/reports" Jwt__Secret="STAB-liveness-secret-not-for-production-0123456789" \
  Jwt__Username=admin Jwt__Password='Stability-Only-Password!42' StabilityTesting__Enabled=true \
  StabilityTesting__Secret=liveness StabilityTesting__LivenessMarkerPath="$marker" \
  dotnet "$PUBLISH/EdgeGateway.Host.dll" >"$temp/host.log" 2>&1 &
  pid=$!
  deadline=$((SECONDS+30))
  until curl --silent --fail "http://127.0.0.1:$port/health/live" >/dev/null; do
    if ! kill -0 "$pid" 2>/dev/null || (( SECONDS >= deadline )); then cat "$temp/host.log" >&2; kill "$pid" 2>/dev/null || true; exit 1; fi
    sleep .02
  done
  live_at="$(node -e 'process.stdout.write(String(Date.now()))')"; run_at="$(cat "$marker")"; elapsed=$((live_at-run_at)); values+=("$elapsed")
  printf 'run %02d: %d ms\n' "$run" "$elapsed"
  kill "$pid"; wait "$pid" 2>/dev/null || true; rm -rf "$temp"
  if (( elapsed >= 3000 )); then echo "Liveness exceeded 3000 ms without retry" >&2; exit 1; fi
done
printf '%s\n' "${values[*]}" | python3 -c 'import statistics,sys;v=list(map(int,sys.stdin.read().split()));print(f"min={min(v)} median={statistics.median(v):g} max={max(v)} ms")'
