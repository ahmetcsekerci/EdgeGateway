#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TEMP_ROOT="$(mktemp -d -t edgegateway-stab1-XXXXXX)"
trap 'rm -rf "$TEMP_ROOT"' EXIT
: "${E2E_PORT:?E2E_PORT is required}"
npm run build
dotnet publish "$ROOT/src/EdgeGateway.Host/EdgeGateway.Host.csproj" \
  --configuration Release \
  -p:EdgePublishReadyToRun=true \
  --disable-build-servers \
  --output "$TEMP_ROOT/publish"
( until curl --silent --fail "http://127.0.0.1:${E2E_PORT}/health/live" >/dev/null; do sleep 0.02; done
  node -e 'process.stdout.write(String(Date.now()))' > "/tmp/edgegateway-e2e-${E2E_PORT}.live-at" ) &
export ASPNETCORE_ENVIRONMENT=Testing
export ASPNETCORE_URLS="http://127.0.0.1:${E2E_PORT}"
export EDGE_DATA_PATH="$TEMP_ROOT/data"
export Sqlite__ConnectionString="Data Source=$TEMP_ROOT/stability.db"
export DataProtection__KeysPath="$TEMP_ROOT/keys"
export Reporting__ReportsDirectory="$TEMP_ROOT/reports"
export Jwt__Secret="STAB-1-testing-signing-secret-not-for-production-0123456789"
export Jwt__Username=admin
export Jwt__Password="Stability-Only-Password!42"
export StabilityTesting__Enabled=true
export StabilityTesting__Secret="${STABILITY_TEST_SECRET:?run.mjs must provide a process-scoped secret}"
export StabilityTesting__LivenessMarkerPath="/tmp/edgegateway-e2e-${E2E_PORT}.run-at"
cd "$ROOT/src/EdgeGateway.Host"
exec dotnet "$TEMP_ROOT/publish/EdgeGateway.Host.dll"
