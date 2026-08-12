# Historian Store-and-Forward

EdgeGateway uses the local `SensorData` historian itself as the durable outbound queue. A separate duplicate queue is deliberately avoided: every historian row has a monotonically increasing ID and `SyncStatus.LastAcknowledgedId` is the persisted delivery cursor.

Configure a remote collector with:

- `EDGE_SYNC_HTTP_ENDPOINT=https://collector.example/edge-ingest`
- `EDGE_SYNC_HTTP_TOKEN=<optional bearer token>`

For each ordered batch EdgeGateway sends `X-EdgeGateway-Batch-Id`, `X-EdgeGateway-First-Id` and `X-EdgeGateway-Last-Id`. The collector MUST persist the complete batch idempotently and return the persisted last row ID in `X-EdgeGateway-Ack-Last-Id`.

A plain HTTP 2xx response is not sufficient. Missing or mismatched ACK keeps the cursor unchanged, therefore the identical batch is retried later. HTTP 408, 429 and 5xx responses are retried with exponential backoff. Permanent 4xx responses fail immediately and remain pending for operator correction.

This design gives at-least-once transport with deterministic replay. The receiver must deduplicate on historian row ID and/or batch ID.
