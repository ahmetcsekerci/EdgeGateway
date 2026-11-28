#!/usr/bin/env python3
"""Validate release-governance baselines and optional commercial approval evidence."""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path


REQUIRED_DOCUMENTS = {
    "SECURITY.md": ("Supported releases", "Reporting a vulnerability"),
    "docs/PLATFORM_SUPPORT.md": ("Development baseline", "Unverified environments"),
    "docs/LIFECYCLE_POLICY.md": ("Current status", "Future release channels", "End of life"),
    "docs/SUPPORT_POLICY.md": ("Current support", "Reporting a problem"),
    "docs/THIRD_PARTY_NOTICES_POLICY.md": ("Release process", "Automated metadata is evidence"),
    "docs/COMMERCIAL_RELEASE_CHECKLIST.md": ("Not a commercial release", "Release checklist"),
    "docs/RELEASE_SUPPORT_POLICY.md": ("Current status", "No service commitment", "do not grant a commercial licence"),
}

DIGEST = re.compile(r"^sha256:[0-9a-f]{64}$")


def validate_baseline(root: Path) -> list[str]:
    errors: list[str] = []
    for relative, markers in REQUIRED_DOCUMENTS.items():
        path = root / relative
        if not path.is_file():
            errors.append(f"missing required policy: {relative}")
            continue
        content = path.read_text(encoding="utf-8")
        for marker in markers:
            if marker not in content:
                errors.append(f"{relative}: missing required statement: {marker}")

    readme = root / "README.md"
    if readme.is_file():
        content = readme.read_text(encoding="utf-8")
        for link in ("SECURITY.md", "docs/RELEASE_SUPPORT_POLICY.md"):
            if link not in content:
                errors.append(f"README.md: missing link to {link}")
    else:
        errors.append("missing README.md")
    return errors


def validate_commercial_manifest(root: Path, manifest_path: Path) -> list[str]:
    errors: list[str] = []
    try:
        data = json.loads(manifest_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        return [f"cannot read commercial manifest: {exc}"]

    if not DIGEST.fullmatch(str(data.get("releaseDigest", ""))):
        errors.append("commercial manifest: releaseDigest must be sha256:<64 lowercase hex>")
    for field in ("approvedBy", "approvedAtUtc"):
        if not str(data.get(field, "")).strip():
            errors.append(f"commercial manifest: {field} is required")
    for field in ("licenseApproved", "supportApproved", "legalReviewApproved"):
        if data.get(field) is not True:
            errors.append(f"commercial manifest: {field} must be true")
    for field in ("licenseDocument", "thirdPartyNotices"):
        value = data.get(field)
        if not isinstance(value, str) or not value.strip():
            errors.append(f"commercial manifest: {field} is required")
            continue
        candidate = (root / value).resolve()
        try:
            candidate.relative_to(root.resolve())
        except ValueError:
            errors.append(f"commercial manifest: {field} must stay inside the repository")
            continue
        if not candidate.is_file():
            errors.append(f"commercial manifest: {field} file does not exist: {value}")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--commercial-manifest", type=Path)
    args = parser.parse_args()

    root = args.root.resolve()
    errors = validate_baseline(root)
    if args.commercial_manifest:
        manifest = args.commercial_manifest
        if not manifest.is_absolute():
            manifest = root / manifest
        errors.extend(validate_commercial_manifest(root, manifest))

    if errors:
        for error in errors:
            print(f"ERROR: {error}", file=sys.stderr)
        return 1
    mode = "manifest evidence" if args.commercial_manifest else "documentation baseline"
    print(f"Release documentation check passed: {mode}. This is not production or commercial approval.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
