# OT security hardening

Use unique strong accounts and least-privilege roles; retain per-area/per-tag authorization. Rotate JWT and device credentials through environment/Docker secret files, restrict their filesystem permissions, and never include plaintext values in logs or support bundles. Terminate TLS, segment management and control networks, restrict egress, synchronize time and export audit records.

Review OPC UA certificate fingerprints out of band before trust, explicitly reject unknown certificates, alert before expiry and remove obsolete trust entries. Keep production defaults fail-closed. AI output is untrusted advice requiring human review and has no control endpoint. Align final controls with the site's IEC 62443 risk assessment rather than treating this guide as certification.
