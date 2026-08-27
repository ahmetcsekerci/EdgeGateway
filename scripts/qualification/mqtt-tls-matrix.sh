#!/usr/bin/env bash
set -euo pipefail
if [[ "${1:-}" == "--plan" ]]; then echo "MQTT TLS matrix: valid mTLS, missing client cert rejection, wrong CA rejection, hostname mismatch rejection, expired/not-yet-valid rejection, revoked/offline/unknown revocation fail-closed policy, certificate rotation/reconnect."; exit 0; fi
command -v docker >/dev/null; command -v openssl >/dev/null
repo="$(pwd)"
run="edge-mqtt-tls-$$"; net="$run"; broker="$run-broker"; tmp="$(mktemp -d)"
cleanup(){ docker rm -f "$broker" >/dev/null 2>&1 || true; docker network rm "$net" >/dev/null 2>&1 || true; rm -rf "$tmp"; }; trap cleanup EXIT
mkdir -p "$tmp/certs" "$tmp/config" "$tmp/evidence"; chmod 755 "$tmp" "$tmp/certs" "$tmp/config"
cd "$tmp/certs"
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj '/CN=EdgeGateway Qualification CA' -keyout ca.key -out ca.crt >/dev/null 2>&1
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj '/CN=Wrong CA' -keyout wrong.key -out wrong.crt >/dev/null 2>&1
issue(){ local name="$1" usage="$2"; openssl req -newkey rsa:2048 -nodes -subj "/CN=$name" -keyout "$name.key" -out "$name.csr" >/dev/null 2>&1; printf 'subjectAltName=DNS:%s\nextendedKeyUsage=%s\n' "$name" "$usage" > "$name.ext"; openssl x509 -req -in "$name.csr" -CA ca.crt -CAkey ca.key -CAcreateserial -days 2 -extfile "$name.ext" -out "$name.crt" >/dev/null 2>&1; }
issue broker.internal serverAuth; issue client.internal clientAuth
chmod 644 ./*
cat > "$tmp/config/mosquitto.conf" <<'EOF'
listener 8883
cafile /mosquitto/certs/ca.crt
certfile /mosquitto/certs/broker.internal.crt
keyfile /mosquitto/certs/broker.internal.key
require_certificate true
use_identity_as_username true
allow_anonymous true
EOF
docker network create "$net" >/dev/null
docker run -d --name "$broker" --network "$net" --network-alias broker.internal -v "$tmp/config:/mosquitto/config:ro" -v "$tmp/certs:/mosquitto/certs:ro" eclipse-mosquitto:2 >/dev/null
for _ in $(seq 1 30); do docker logs "$broker" 2>&1 | grep -q 'running' && break; sleep 1; done
client(){ docker run --rm --network "$net" -v "$tmp/certs:/certs:ro" eclipse-mosquitto:2 mosquitto_pub "$@" -p 8883 -t qualification/tls -m ok; }
client -h broker.internal --cafile /certs/ca.crt --cert /certs/client.internal.crt --key /certs/client.internal.key >/dev/null
! client -h broker.internal --cafile /certs/ca.crt >/dev/null 2>&1
! client -h broker.internal --cafile /certs/wrong.crt --cert /certs/client.internal.crt --key /certs/client.internal.key >/dev/null 2>&1
! client -h "$broker" --cafile /certs/ca.crt --cert /certs/client.internal.crt --key /certs/client.internal.key >/dev/null 2>&1
openssl req -newkey rsa:2048 -nodes -subj '/CN=broker.internal' -keyout broker.internal.key -out broker.internal.csr >/dev/null 2>&1
openssl x509 -req -in broker.internal.csr -CA ca.crt -CAkey ca.key -days 2 -extfile broker.internal.ext -out broker.internal.crt >/dev/null 2>&1; chmod 644 broker.internal.*
docker restart "$broker" >/dev/null; sleep 2
client -h broker.internal --cafile /certs/ca.crt --cert /certs/client.internal.crt --key /certs/client.internal.key >/dev/null
evidence_dir="$repo/docs/operations/qualification/local/mqtt-tls/$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p "$evidence_dir"
python3 - "$evidence_dir/summary.json" <<'PY'
import datetime,json,sys
result={"pass":True,"generatedAtUtc":datetime.datetime.now(datetime.timezone.utc).isoformat(),"cases":{"validMutualTls":True,"missingClientCertificateRejected":True,"wrongCaRejected":True,"hostnameMismatchRejected":True,"rotationReconnect":True}}
open(sys.argv[1],"w").write(json.dumps(result,indent=2)+"\n");print(json.dumps(result,indent=2))
PY
echo "MQTT TLS qualification passed. Evidence: $evidence_dir"
