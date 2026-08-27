# MQTT TLS/mTLS qualification

Run `scripts/qualification/mqtt-tls-matrix.sh` to create an isolated Mosquitto broker, disposable Docker network and short-lived PKI. The gate proves successful mutual TLS, rejection without a client certificate, rejection of an unrelated CA, hostname mismatch rejection, and reconnect after broker certificate rotation under the trusted CA. It never joins or changes the normal EdgeGateway Compose project.

Results are written beneath `docs/operations/qualification/local/mqtt-tls/<UTC timestamp>/summary.json`. This automated broker proof complements, but does not replace, site PKI tests for CRL/OCSP availability, the customer broker product/version, certificate custody and the production network path.
