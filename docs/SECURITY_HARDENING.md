# Security Hardening

## Production invariants

Production startup fails closed unless it receives an explicit JWT secret of at least 32 characters, an explicit bootstrap administrator name and a 12–128 character non-common password. Supply secrets outside source control; `.env` is ignored by Git but is still plaintext on disk and may not meet a site's secret-management requirements.

The production overlay rejects the development simulator/broker by default. It also requires real MQTT, Modbus and OPC UA endpoints, disables acceptance of untrusted OPC UA certificates by default, and denies cross-origin browser requests unless explicit HTTPS origins are configured.

## Network

- Expose only HAProxy, preferably behind site-approved TLS termination or the optional tunnel with an operator-configured access policy.
- Keep SQLite, Docker, the HA network, simulator ports, MQTT and PLC protocols off untrusted networks.
- Restrict outbound PLC/broker/SMTP/northbound traffic to commissioned destinations.
- Preserve accurate NTP time for tokens, certificates, historian, alarms and audit evidence.
- Apply the [network/firewall matrix](operations/network-firewall-matrix.md) during FAT/SAT.

Development host ports bind to `127.0.0.1` by default. The optional production direct-ingress overlay terminates TLS 1.2+ using the mandatory `EDGE_TLS_PEM` bundle and publishes only port 8443 by default. Set `EDGE_PUBLIC_BIND` deliberately and retain site firewall controls.

Production application traffic is accepted as HTTPS only after one exact,
configured HAProxy hop supplies the scheme. HAProxy deletes caller-controlled
forwarding headers and reconstructs them from the transport peer. Plaintext
non-health traffic reaching Kestrel is rejected with HTTP 426.

## Protocol limitations

The bundled development Mosquitto configuration is anonymous/plaintext and must not be used in production. OPC UA production commissioning must use an approved security policy and trusted certificates. Production startup requires MQTT TLS with certificate revocation checks. The primary MQTT adapter supports the system trust store or a private CA (`MQTT__CaCertificatePath`), explicit broker identity (`MQTT__TlsTargetHost`), and optional PKCS#12 mutual-TLS credentials (`MQTT__ClientCertificatePath` and the write-only `MQTT__ClientCertificatePassword`). TLS 1.2 or 1.3 is enforced; name, validity, chain, and configured revocation failures are fail-closed. Sparkplug B uses the shared MQTT TLS helper when TLS is enabled; configure and validate the adapter's TLS and trust settings before use.

## Host and storage

- Run the gateway as its non-root runtime user; provision bind mounts with matching least-privilege ownership.
- Encrypt the host/storage media when required by the threat model.
- Protect `/data`, `/ha`, `/reports`, backup sidecars, data-protection keys and exported support bundles.
- Rotate credentials/certificates through a controlled process and retest reconnect/restart behavior.
- Monitor failed logins, authorization failures, disk pressure, backup verification and recovery audit integrity.

This checklist is not a substitute for an IEC 62443/site risk assessment, penetration test, dependency/SBOM gate or product security response process.

## Public demo and secret handling

A public demo administrator is an intentionally untrusted user. Keep that deployment isolated from real devices, private network services and sensitive data. Leave paid integrations unconfigured unless their budget and egress are constrained.

The reserved `demo-admin` account is enabled only when Development demo access is explicitly on. On startup with demo access off, an existing reserved account is disabled and its security version changes, invalidating issued sessions. Startup stops if disabling it would leave no private administrator. The 48-hour history setting is independent of account access.

The built-in release and dependency checks must actually run against a candidate; source review alone cannot establish that dependencies or containers are free of vulnerabilities.

## Runtime lifecycle

The source currently targets .NET 8. Microsoft ended .NET 8 support on 10 November 2026. See the [Microsoft lifecycle record](https://learn.microsoft.com/en-us/lifecycle/products/microsoft-net-and-net-core). A supported runtime upgrade, dependency review and full regression/container validation are required before treating a new deployment as security-maintained. The documentation review does not claim that migration has been completed.
