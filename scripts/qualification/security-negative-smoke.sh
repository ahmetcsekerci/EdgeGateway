#!/usr/bin/env bash
set -euo pipefail
if [[ "${1:-}" == "--plan" ]]; then
  echo "Security negative smoke: unauthenticated admin/API denial, invalid bearer denial, forwarding-header spoof containment, hostile CORS denial, TRACE denial, encoded traversal containment, security headers."
  exit 0
fi
command -v curl >/dev/null
base="${EDGE_BASE:?EDGE_BASE must identify the isolated qualification gateway}"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
status(){ curl --silent --show-error --max-time 10 -o /dev/null -w '%{http_code}' "$@"; }
expect(){ local wanted="$1" actual="$2" label="$3"; [[ "$actual" == "$wanted" ]] || { echo "$label: expected HTTP $wanted, got $actual" >&2; exit 1; }; }

curl --silent --show-error --max-time 10 -D "$tmp/headers" -o /dev/null "$base/health/live"
grep -qi '^X-Content-Type-Options: nosniff' "$tmp/headers"
grep -qi '^X-Frame-Options:' "$tmp/headers"
for route in /api/admin/backups /api/admin/configuration-packages/staged /api/admin/users/ /api/private/admin/config; do
  expect 401 "$(status "$base$route")" "anonymous access $route"
done
expect 401 "$(status -H 'Authorization: Bearer invalid.invalid.invalid' "$base/api/admin/backups")" "invalid bearer"
expect 401 "$(status -H 'X-Forwarded-For: 127.0.0.1' -H 'X-Forwarded-Proto: https' "$base/api/admin/backups")" "forwarded-header spoof"
cors_headers="$tmp/cors"
curl --silent --show-error --max-time 10 -D "$cors_headers" -o /dev/null -X OPTIONS -H 'Origin: https://evil.invalid' -H 'Access-Control-Request-Method: GET' "$base/api/admin/backups"
if grep -qi '^Access-Control-Allow-Origin: https://evil.invalid' "$cors_headers"; then echo "Hostile CORS origin was allowed" >&2; exit 1; fi
trace="$(status -X TRACE "$base/api/auth/login")"
[[ "$trace" == 401 || "$trace" == 405 ]] || { echo "TRACE method returned HTTP $trace" >&2; exit 1; }
traversal_body="$tmp/traversal"
traversal="$(curl --silent --show-error --max-time 10 -o "$traversal_body" -w '%{http_code}' "$base/api/%2e%2e/%2e%2e/etc/passwd")"
[[ "$traversal" == 200 || "$traversal" == 400 || "$traversal" == 404 ]] || { echo "Encoded traversal returned HTTP $traversal" >&2; exit 1; }
if grep -Eq '(^|\n)root:[^:]*:[0-9]+:[0-9]+:' "$traversal_body"; then echo "Encoded traversal exposed host file content" >&2; exit 1; fi
echo "Security negative smoke passed for $base"
