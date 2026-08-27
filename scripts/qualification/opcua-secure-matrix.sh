#!/usr/bin/env bash
set -euo pipefail
if [[ "${1:-}" == "--plan" ]]; then
  echo "Secure OPC UA matrix: Basic256Sha256/SignAndEncrypt only, pinned server certificate, browse, write/read, history, wrong-certificate rejection, certificate rotation and reconnect."
  exit 0
fi
command -v docker >/dev/null
command -v openssl >/dev/null
repo="$(pwd)"; run="edge-opcua-secure-$$"; net="$run"; server="$run-server"; image="$run-image"; tmp="$(mktemp -d)"
cleanup(){ docker rm -f "$server" >/dev/null 2>&1 || true; docker network rm "$net" >/dev/null 2>&1 || true; docker image rm "$image" >/dev/null 2>&1 || true; rm -rf "$tmp"; }; trap cleanup EXIT
mkdir -p "$tmp/certs" "$tmp/evidence"; chmod 755 "$tmp" "$tmp/certs" "$tmp/evidence"
issue(){ local name="$1"; openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=$name" -addext "subjectAltName=DNS:$name,URI:urn:edgegateway:opcua:$name" -keyout "$tmp/certs/$name-key.pem" -out "$tmp/certs/$name-cert.pem" >/dev/null 2>&1; }
issue secure-opcua; issue qualification-client; issue wrong-opcua
chmod 644 "$tmp/certs"/*
docker network create "$net" >/dev/null
docker build -q -t "$image" -f simulator/plant/Dockerfile simulator/plant >/dev/null
start_server(){
  docker rm -f "$server" >/dev/null 2>&1 || true
  docker run -d --name "$server" --network "$net" --network-alias secure-opcua \
    -e OPCUA_PORT=50000 -e MQTT_BROKER=unavailable -e OPCUA_QUALIFICATION_MODE=true \
    -e OPCUA_SECURITY_CERT=/certs/secure-opcua-cert.pem -e OPCUA_SECURITY_KEY=/certs/secure-opcua-key.pem \
    -v "$tmp/certs:/certs:ro" "$image" >/dev/null
  for _ in $(seq 1 40); do docker logs "$server" 2>&1 | grep -q 'simulator online' && return; sleep 1; done
  docker logs "$server" >&2; return 1
}
client(){
  docker run --rm --hostname qualification-client --network "$net" -v "$repo/scripts/qualification:/qualification:ro" -v "$tmp:/work" "$image" \
    python /qualification/opcua-secure-client.py --endpoint opc.tcp://secure-opcua:50000/ \
    --client-cert /work/certs/qualification-client-cert.pem --client-key /work/certs/qualification-client-key.pem "$@"
}
start_server
client --server-cert /work/certs/secure-opcua-cert.pem --output /work/evidence/initial.json >/dev/null
if client --server-cert /work/certs/wrong-opcua-cert.pem >/dev/null 2>&1; then echo "Wrong pinned OPC UA certificate was accepted" >&2; exit 1; fi
cp "$tmp/certs/secure-opcua-cert.pem" "$tmp/certs/previous-secure-opcua-cert.pem"
issue secure-opcua; chmod 644 "$tmp/certs"/*; start_server
if client --server-cert /work/certs/previous-secure-opcua-cert.pem >/dev/null 2>&1; then echo "Rotated OPC UA server accepted stale pin" >&2; exit 1; fi
client --server-cert /work/certs/secure-opcua-cert.pem --output /work/evidence/rotated.json >/dev/null
evidence_dir="$repo/docs/operations/qualification/local/opcua-secure/$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p "$evidence_dir"; cp "$tmp/evidence"/*.json "$evidence_dir/"
python3 - "$evidence_dir/summary.json" <<'PY'
import datetime,json,sys
result={"pass":True,"generatedAtUtc":datetime.datetime.now(datetime.timezone.utc).isoformat(),"cases":{"secureBrowseWriteHistory":True,"wrongCertificateRejected":True,"stalePinRejectedAfterRotation":True,"rotationReconnect":True}}
open(sys.argv[1],"w").write(json.dumps(result,indent=2)+"\n");print(json.dumps(result,indent=2))
PY
echo "Secure OPC UA qualification passed. Evidence: $evidence_dir"
