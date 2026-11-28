# Deployment

## Compose overlays and profiles

| Purpose | Files/profiles | Result |
|---|---|---|
| Local demo | automatic base + `docker-compose.override.yml` | Gateway, HAProxy, broker and simulator; loopback host ports |
| Production, internal ingress | `-f docker-compose.yml -f docker-compose.production.yml` | Standalone gateway and HAProxy; no host port |
| Production, direct ingress | Add `-f docker-compose.production.direct.yml` | TLS-terminating HAProxy on `EDGE_PUBLIC_BIND:EDGE_PUBLIC_TLS_PORT` |
| Production, tunnel ingress | Add `--profile tunnel` and provision Cloudflare files | Starts the tunnel connector; no direct host listener |
| Active/passive | Add `--profile ha` | Starts the passive member; use only after HA commissioning |
| Demo dependencies with production overlay | Add `--profile demo` | Test-only; never a field deployment |

Supply production values through the deployment secret/configuration mechanism. Required interpolation variables are `JWT_SECRET`, `JWT_USERNAME`, `JWT_PASSWORD`, `MQTT_HOST`, `MQTT_TOPIC`, `MODBUS_HOST` and `OPCUA_ENDPOINT`. Production MQTT defaults to port 8883 and always enables TLS and certificate revocation checks. For a private broker PKI, mount the CA and set `MQTT_CA_CERTIFICATE_PATH`; optionally mount a PKCS#12 client identity and set `MQTT_CLIENT_CERTIFICATE_PATH` plus `MQTT_CLIENT_CERTIFICATE_PASSWORD`. Set `MQTT_TLS_TARGET_HOST` when the network address differs from the certificate DNS identity. The runtime also rejects a short/default secret, missing/common bootstrap credentials, plaintext MQTT, untrusted OPC UA certificates and unsafe production CORS values.

Production direct ingress is intentionally explicit and requires a PEM bundle
containing the leaf certificate, intermediates, and private key:

```bash
EDGE_TLS_PEM=/secure/edgegateway.pem docker compose -f docker-compose.yml \
  -f docker-compose.production.yml \
  -f docker-compose.production.direct.yml \
  up -d --build --wait
```

The direct overlay enforces TLS 1.2+ and publishes only the TLS listener (default
8443). Its internal port 8080 accepts health probes only. The application also
rejects non-health plaintext management traffic with HTTP 426, so a proxy or
network mistake cannot silently downgrade production access. See the
[network matrix](operations/network-firewall-matrix.md).

## State and ownership

Settings → General → **Demo mode** enables a persisted 48-hour telemetry history
window. It is off by default. Enabling it requests an immediate cleanup, followed
by checks every five minutes, without requiring a store-and-forward acknowledgement.
Cleanup uses small committed batches; disabling the toggle stops the active demo
cleanup and requires no restart. Normal retention and audit policies still apply.
Accounts, configuration, backups and active alarms are not removed by this feature.
This local preference is preserved across portable configuration activation.
SQLite reuses pages freed by deletion; the existing database file does not shrink
automatically. Reclaiming its old high-water size requires separate maintenance.

The default development Compose override enables public demo access. On startup,
it creates or repairs the separate `demo-admin` account, including when other users
already exist. The login page displays its credentials with copy and autofill
buttons. Set `DEMO_ENABLED=false` in `.env` and restart to hide the card and disable the
reserved demo account. Issued sessions are invalidated by the account's security
version change. Startup stops if that account is the only active administrator;
create a private administrator before retiring demo access. The same check applies
outside Development. The 48-hour history toggle does not control demo login.

The application runs as non-root UID/GID 1654. `edge-storage-init` normalizes named-volume roots before a gateway member starts. For bind mounts, provision equivalent ownership and permissions yourself. Never mount the Docker socket into the application.

Named volumes are durable across `up`, `restart`, container recreation and `down`. `down -v` is destructive. Backups stored only inside `edge-data` do not protect against loss of the host; export the verified database and its metadata sidecar to independent storage.

## Trusted proxy boundary

- HAProxy overwrites both `X-Forwarded-For` and `X-Forwarded-Proto`; caller-supplied values are never propagated.
- ASP.NET accepts one forwarded hop only from the exact fixed HAProxy address.
- The direct TLS listener marks requests HTTPS. The tunnel path is marked HTTPS only when the transport peer is the fixed tunnel connector address.
- `edge-proxy-net` is an internal Docker network shared only by gateway members and HAProxy; broker/simulator workloads cannot impersonate the trusted proxy.

## Health and restart behavior

- Gateway containers probe `/health/live`; the production image includes the same probe contract.
- HAProxy probes `/health/ready`, which requires elected leadership, SQLite connectivity and disk usage below the hard failure threshold.
- Mosquitto and the simulator have explicit health checks; development startup waits for them before starting the gateway.
- Services use `restart: unless-stopped`. Docker does not automatically restart a merely unhealthy container, so external monitoring must alert and/or apply a site-approved remediation policy.

## Upgrade and rollback

Follow [UPGRADE_ROLLBACK.md](UPGRADE_ROLLBACK.md). For a separately qualified release, deploy its immutable image digest and keep the previous approved digest. The workflow definition alone is not evidence that such a release exists. Infrastructure sidecars still require a commissioned digest manifest before field rollout.
