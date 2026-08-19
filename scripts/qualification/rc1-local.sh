#!/usr/bin/env bash
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT"

MODE="${1:-all}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
EVIDENCE_DIR="$ROOT/docs/operations/qualification/local"
LOG_DIR="$EVIDENCE_DIR/logs/$STAMP"
REPORT="$EVIDENCE_DIR/latest-${MODE}.md"
mkdir -p "$LOG_DIR"

SUPPLY_STATUS="SKIPPED"
BROWSER_STATUS="SKIPPED"
PERFORMANCE_STATUS="SKIPPED"
CAPACITY_STATUS="SKIPPED"

run_logged() {
  local name="$1"; shift
  echo "==> $name"
  "$@" >"$LOG_DIR/${name}.log" 2>&1
  local code=$?
  if [[ $code -ne 0 ]]; then
    echo "FAILED: $name (exit $code)"
    tail -n 80 "$LOG_DIR/${name}.log" || true
  else
    echo "PASS: $name"
  fi
  return $code
}

supply_gate() {
  local failed=0
  run_logged nuget-audit dotnet restore EdgeGateway.sln -p:NuGetAudit=true -p:NuGetAuditMode=all '-p:WarningsAsErrors=NU1901;NU1902;NU1903;NU1904' || failed=1
  run_logged npm-ci npm --prefix frontend ci || failed=1
  run_logged npm-audit npm --prefix frontend audit --audit-level=high || failed=1
  run_logged release-container docker build -t edgegateway-rc1:local -f src/EdgeGateway.Host/Dockerfile . || failed=1

  if [[ $failed -eq 0 ]]; then
    if command -v syft >/dev/null 2>&1; then
      run_logged sbom syft edgegateway-rc1:local -o "spdx-json=$LOG_DIR/edgegateway-sbom.spdx.json" || failed=1
    elif docker sbom --help >/dev/null 2>&1; then
      run_logged sbom bash -lc "docker sbom --format spdx-json edgegateway-rc1:local > '$LOG_DIR/edgegateway-sbom.spdx.json'" || failed=1
    else
      run_logged sbom bash -lc "docker run --rm -v /var/run/docker.sock:/var/run/docker.sock anchore/syft:v1.30.0 edgegateway-rc1:local -o spdx-json > '$LOG_DIR/edgegateway-sbom.spdx.json'" || failed=1
    fi

    if command -v trivy >/dev/null 2>&1; then
      run_logged trivy trivy image --exit-code 1 --ignore-unfixed --severity HIGH,CRITICAL edgegateway-rc1:local || failed=1
    else
      run_logged trivy docker run --rm -v /var/run/docker.sock:/var/run/docker.sock aquasec/trivy:0.65.0 image --exit-code 1 --ignore-unfixed --severity HIGH,CRITICAL edgegateway-rc1:local || failed=1
    fi
  fi

  [[ $failed -eq 0 ]] && SUPPLY_STATUS="PASS" || SUPPLY_STATUS="FAIL"
}

browser_gate() {
  local failed=0
  run_logged browser-npm-ci npm --prefix frontend ci || failed=1
  if [[ $failed -eq 0 ]]; then
    run_logged playwright-install bash -lc 'cd frontend && npx playwright install chromium' || failed=1
  fi
  if [[ $failed -eq 0 ]]; then
    run_logged browser-uat npm --prefix frontend run test:e2e || failed=1
  fi
  [[ $failed -eq 0 ]] && BROWSER_STATUS="PASS" || BROWSER_STATUS="FAIL"
}

performance_gate() {
  local failed=0
  run_logged performance-npm-ci npm --prefix frontend ci || failed=1
  if [[ $failed -eq 0 ]]; then
    run_logged performance-playwright-install bash -lc 'cd frontend && npx playwright install chromium' || failed=1
  fi
  if [[ $failed -eq 0 ]]; then
    run_logged stab4-performance npm --prefix frontend run test:e2e:performance || failed=1
  fi
  [[ $failed -eq 0 ]] && PERFORMANCE_STATUS="PASS" || PERFORMANCE_STATUS="FAIL"
}

capacity_gate() {
  if run_logged capacity bash scripts/qualification/rc1-capacity.sh; then
    CAPACITY_STATUS="PASS"
  else
    CAPACITY_STATUS="FAIL"
  fi
}

case "$MODE" in
  supply) supply_gate ;;
  browser) browser_gate ;;
  performance) performance_gate ;;
  capacity) capacity_gate ;;
  all)
    supply_gate
    browser_gate
    performance_gate
    capacity_gate
    ;;
  *)
    echo "Usage: $0 [supply|browser|performance|capacity|all]" >&2
    exit 64
    ;;
esac

cat > "$REPORT" <<EOF
# EdgeGateway RC1 local qualification

- Generated UTC: $STAMP
- Mode: $MODE
- Supply-chain: $SUPPLY_STATUS
- Browser UAT: $BROWSER_STATUS
- STAB-4 performance: $PERFORMANCE_STATUS
- 5k/20k/50k capacity: $CAPACITY_STATUS
- Log directory: docs/operations/qualification/local/logs/$STAMP

## Interpretation

- PASS means the selected gate completed successfully on this machine.
- FAIL means at least one required command failed; inspect the corresponding log.
- STAB-4 measures browser/runtime regression. The separate capacity gate measures 5k/20k/50k configuration/historian storage and authenticated read behavior.
- Capacity does **not** claim equivalent simultaneous field-protocol acquisition throughput; target-hardware load and soak remain separate qualification evidence.
- When local Syft/Trivy CLIs are unavailable, pinned scanner containers are used through the Docker socket; no extra host installation is required.
EOF

cat "$REPORT"

if [[ "$SUPPLY_STATUS" == "FAIL" || "$BROWSER_STATUS" == "FAIL" || "$PERFORMANCE_STATUS" == "FAIL" || "$CAPACITY_STATUS" == "FAIL" ]]; then
  exit 1
fi
exit 0
