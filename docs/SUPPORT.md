# Support and troubleshooting

Start with health, storage capacity, node/leader identity, adapter diagnostics, certificate status, tag quality/provenance and clock synchronization. Capture the exact version/commit, schema, incident time window and reproduction steps. Generate a support bundle containing build metadata, redacted configuration summary and bounded sanitized logs; inspect it under site policy before transfer.

Do not send databases, private keys, passwords or raw process data unless explicitly approved. For ingestion failures, preserve the data plane and store-and-forward queue before restarting. For unsafe control/audit/fencing states, stop writes and investigate fail-closed. Recovery escalation should reference the validated backup and restore-drill result.
