#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TEMP_ROOT="$(mktemp -d -t edgegateway-stab1-XXXXXX)"
trap 'rm -rf "$TEMP_ROOT"' EXIT
: "${E2E_PORT:?E2E_PORT is required}"
npm run build
dotnet build "$ROOT/src/EdgeGateway.Host/EdgeGateway.Host.csproj" --configuration Release
export ASPNETCORE_ENVIRONMENT=Testing
export ASPNETCORE_URLS="http://127.0.0.1:${E2E_PORT}"
export Sqlite__ConnectionString="Data Source=$TEMP_ROOT/stability.db"
export DataProtection__KeysPath="$TEMP_ROOT/keys"
export Reporting__ReportsDirectory="$TEMP_ROOT/reports"
export Jwt__Secret="STAB-1-testing-signing-secret-not-for-production-0123456789"
export Jwt__Username=admin
export Jwt__Password="Stability-Only-Password!42"
export StabilityTesting__Enabled=true
export StabilityTesting__Secret="${STABILITY_TEST_SECRET:-stab1-random-process-secret}"
export RateLimit__LoginMaxRequests=200
export RateLimit__MaxRequestsPerWindow=100000
cd "$ROOT/src/EdgeGateway.Host"
exec dotnet "$ROOT/src/EdgeGateway.Host/bin/Release/net8.0/EdgeGateway.Host.dll"
