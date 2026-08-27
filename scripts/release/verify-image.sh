#!/usr/bin/env bash
set -euo pipefail

image_ref="${1:-}"
repository="${2:-}"

if [[ ! "$image_ref" =~ ^[^[:space:]@]+@sha256:[0-9a-f]{64}$ ]]; then
  echo "Refusing deployment: image must be an immutable name@sha256:digest reference." >&2
  exit 64
fi
if [[ ! "$repository" =~ ^[^/[:space:]]+/[^/[:space:]]+$ ]]; then
  echo "Usage: $0 <registry/image@sha256:digest> <owner/repository>" >&2
  exit 64
fi
command -v gh >/dev/null || { echo "GitHub CLI is required to verify release provenance." >&2; exit 69; }

gh attestation verify "oci://${image_ref}" --repo "$repository"
printf 'Verified immutable release image: %s\n' "$image_ref"
