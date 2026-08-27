#!/usr/bin/env python3
"""Generate deterministic third-party notices from an exact SPDX JSON SBOM."""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from pathlib import Path
from typing import Any


DIGEST = re.compile(r"^sha256:[0-9a-f]{64}$")
UNRESOLVED = {"", "NONE", "NOASSERTION"}


def package_key(package: dict[str, Any]) -> str:
    return f"{package.get('name', '').strip()}@{package.get('versionInfo', '').strip() or 'unknown'}"


def selected_license(package: dict[str, Any]) -> str:
    for field in ("licenseConcluded", "licenseDeclared"):
        value = str(package.get(field, "")).strip()
        if value not in UNRESOLVED:
            return value
    values = sorted({str(x).strip() for x in package.get("licenseInfoFromFiles", []) if str(x).strip() not in UNRESOLVED})
    return " AND ".join(values)


def load_reviews(path: Path | None) -> dict[str, dict[str, str]]:
    if path is None:
        return {}
    data = json.loads(path.read_text(encoding="utf-8"))
    reviews = data.get("reviews", data)
    if not isinstance(reviews, dict):
        raise ValueError("review decisions must be a JSON object")
    result: dict[str, dict[str, str]] = {}
    for key, value in reviews.items():
        if not isinstance(value, dict) or value.get("approved") is not True or not str(value.get("reason", "")).strip():
            raise ValueError(f"review decision '{key}' must contain approved=true and a reason")
        result[str(key)] = {"reason": str(value["reason"]).strip(), "approvedBy": str(value.get("approvedBy", "")).strip()}
    return result


def generate(sbom_path: Path, image_digest: str, release_version: str, reviews_path: Path | None = None) -> tuple[str, list[str]]:
    if not DIGEST.fullmatch(image_digest):
        raise ValueError("image digest must be sha256:<64 lowercase hex>")
    document = json.loads(sbom_path.read_text(encoding="utf-8"))
    if not str(document.get("spdxVersion", "")).startswith("SPDX-2."):
        raise ValueError("input is not a supported SPDX 2.x JSON document")
    packages = document.get("packages")
    if not isinstance(packages, list) or not packages:
        raise ValueError("SPDX document contains no packages")
    reviews = load_reviews(reviews_path)
    described_ids = {
        str(relationship.get("relatedSpdxElement", ""))
        for relationship in document.get("relationships", [])
        if isinstance(relationship, dict)
        and relationship.get("relationshipType") == "DESCRIBES"
        and relationship.get("spdxElementId") == "SPDXRef-DOCUMENT"
    }
    errors: list[str] = []
    rows: list[tuple[str, str, str, str, str]] = []

    for package in packages:
        if not isinstance(package, dict) or not str(package.get("name", "")).strip():
            errors.append("SBOM contains a package without a name")
            continue
        key = package_key(package)
        spdx_id = str(package.get("SPDXID", "")).strip()
        # The product/image described by the SPDX document is first-party. Its
        # distribution licence is handled by the commercial approval gate, not by
        # the third-party notices inventory.
        if spdx_id in described_ids:
            continue
        license_expression = selected_license(package)
        requires_review = not license_expression or "LicenseRef-" in license_expression
        review = reviews.get(spdx_id) or reviews.get(key)
        if requires_review and review is None:
            errors.append(f"{key}: unresolved or custom licence requires an explicit review decision")
            continue
        if not license_expression:
            license_expression = "REVIEWED-NOASSERTION"
        supplier = str(package.get("supplier", "NOASSERTION")).strip()
        copyright_text = str(package.get("copyrightText", "NOASSERTION")).strip()
        review_note = ""
        if review is not None:
            review_note = review["reason"]
            if review.get("approvedBy"):
                review_note += f" (approved by {review['approvedBy']})"
        rows.append((str(package["name"]).strip(), str(package.get("versionInfo", "unknown")).strip() or "unknown", license_expression, supplier, copyright_text + (f"; Review: {review_note}" if review_note else "")))

    sbom_sha = hashlib.sha256(sbom_path.read_bytes()).hexdigest()
    lines = [
        "EdgeGateway Third-Party Notices",
        "================================",
        "",
        f"Release version: {release_version}",
        f"Release image digest: {image_digest}",
        f"SPDX SBOM SHA-256: {sbom_sha}",
        f"SPDX document namespace: {document.get('documentNamespace', 'NOASSERTION')}",
        "",
        "This inventory is generated from the exact release SBOM. It records declared",
        "licence evidence and attribution metadata; it is not a substitute for legal review.",
        "",
    ]
    for name, version, licence, supplier, notice in sorted(rows, key=lambda x: (x[0].casefold(), x[1], x[2])):
        lines.extend([
            f"Package: {name}",
            f"Version: {version}",
            f"Licence: {licence}",
            f"Supplier: {supplier}",
            f"Copyright / review: {notice}",
            "",
        ])
    return "\n".join(lines), errors


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--sbom", type=Path, required=True)
    parser.add_argument("--image-digest", required=True)
    parser.add_argument("--release-version", required=True)
    parser.add_argument("--review-decisions", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    try:
        notices, errors = generate(args.sbom, args.image_digest, args.release_version, args.review_decisions)
    except (OSError, ValueError, json.JSONDecodeError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1
    if errors:
        for error in errors:
            print(f"ERROR: {error}", file=sys.stderr)
        print("No notices file was emitted; resolve every licence decision first.", file=sys.stderr)
        return 1
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(notices, encoding="utf-8")
    print(f"Third-party notices generated for {args.image_digest}: {args.output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
