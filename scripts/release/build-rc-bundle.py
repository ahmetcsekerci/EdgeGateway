#!/usr/bin/env python3
"""Build one verified, immutable EdgeGateway release-candidate evidence bundle."""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import sys
import zipfile
from datetime import date, datetime, timezone
from pathlib import Path


IMAGE = re.compile(r"^[a-zA-Z0-9._:/-]+@sha256:[0-9a-f]{64}$")
SOURCE = re.compile(r"^[0-9a-f]{40}$")
VERSION = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$")


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def validate(args: argparse.Namespace) -> list[str]:
    errors: list[str] = []
    if not VERSION.fullmatch(args.version):
        errors.append("version must be semantic major.minor.patch")
    if not IMAGE.fullmatch(args.image_ref):
        errors.append("image-ref must be an immutable name@sha256:<64 lowercase hex> reference")
    if not SOURCE.fullmatch(args.source_sha):
        errors.append("source-sha must be a 40-character lowercase Git commit")
    if args.channel not in ("Stable", "LTS"):
        errors.append("channel must be Stable or LTS")
    try:
        support_end = date.fromisoformat(args.support_end)
        release_date = date.fromisoformat(args.release_date)
        minimum_months = 24 if args.channel == "LTS" else 12
        if (support_end.year * 12 + support_end.month) - (release_date.year * 12 + release_date.month) < minimum_months:
            errors.append(f"{args.channel} support window must be at least {minimum_months} months")
    except ValueError:
        errors.append("release-date and support-end must use YYYY-MM-DD")
    if not args.provenance_ref.strip():
        errors.append("provenance-ref is required")
    for name in ("sbom", "notices", "release_notes", "rollback", "platform", "lifecycle"):
        path = getattr(args, name)
        if not path.is_file() or path.stat().st_size == 0:
            errors.append(f"{name.replace('_', '-')}: required non-empty file is missing")
    required_paths = [args.sbom, args.notices, args.release_notes, args.rollback, args.platform, args.lifecycle]
    if all(path.is_file() and path.stat().st_size > 0 for path in required_paths):
        digest = args.image_ref.rsplit("@", 1)[-1]
        notices = args.notices.read_text(encoding="utf-8")
        if digest not in notices:
            errors.append("third-party notices are not bound to the release image digest")
        if sha256(args.sbom) not in notices:
            errors.append("third-party notices are not bound to the supplied SBOM")
        notes = args.release_notes.read_text(encoding="utf-8")
        if args.version not in notes:
            errors.append("release notes do not identify the release version")
    return errors


def build(args: argparse.Namespace) -> Path:
    errors = validate(args)
    if errors:
        raise ValueError("; ".join(errors))
    output = args.output_dir.resolve()
    if output == Path(output.anchor) or output == Path.cwd().resolve():
        raise ValueError("output-dir must be a dedicated bundle directory, not a filesystem or project root")
    if output.exists():
        shutil.rmtree(output)
    artefacts = output / "artefacts"
    artefacts.mkdir(parents=True)
    sources = {
        "sbom.spdx.json": args.sbom,
        "THIRD-PARTY-NOTICES.txt": args.notices,
        "RELEASE-NOTES.md": args.release_notes,
        "UPGRADE-ROLLBACK.md": args.rollback,
        "SUPPORTED-PLATFORMS.md": args.platform,
        "LIFECYCLE-POLICY.md": args.lifecycle,
    }
    inventory = []
    for destination, source in sources.items():
        copied = artefacts / destination
        shutil.copyfile(source, copied)
        inventory.append({"path": f"artefacts/{destination}", "sha256": sha256(copied), "bytes": copied.stat().st_size})
    generated_at = args.generated_at or datetime.now(timezone.utc).isoformat()
    manifest = {
        "format": "EdgeGateway.ReleaseCandidate",
        "formatVersion": 1,
        "version": args.version,
        "channel": args.channel,
        "releaseDate": args.release_date,
        "supportEnd": args.support_end,
        "imageReference": args.image_ref,
        "sourceCommit": args.source_sha,
        "provenanceReference": args.provenance_ref,
        "generatedAtUtc": generated_at,
        "artefacts": sorted(inventory, key=lambda item: item["path"]),
    }
    manifest_path = output / "release-manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    bundle = output.with_suffix(".zip")
    if bundle.exists():
        bundle.unlink()
    with zipfile.ZipFile(bundle, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for path in sorted(output.rglob("*")):
            if path.is_file():
                info = zipfile.ZipInfo(path.relative_to(output).as_posix(), date_time=(1980, 1, 1, 0, 0, 0))
                info.compress_type = zipfile.ZIP_DEFLATED
                info.external_attr = 0o100644 << 16
                archive.writestr(info, path.read_bytes())
    return bundle


def parser() -> argparse.ArgumentParser:
    result = argparse.ArgumentParser()
    result.add_argument("--version", required=True)
    result.add_argument("--channel", required=True)
    result.add_argument("--release-date", required=True)
    result.add_argument("--support-end", required=True)
    result.add_argument("--image-ref", required=True)
    result.add_argument("--source-sha", required=True)
    result.add_argument("--provenance-ref", required=True)
    result.add_argument("--sbom", required=True, type=Path)
    result.add_argument("--notices", required=True, type=Path)
    result.add_argument("--release-notes", required=True, type=Path)
    result.add_argument("--rollback", required=True, type=Path)
    result.add_argument("--platform", required=True, type=Path)
    result.add_argument("--lifecycle", required=True, type=Path)
    result.add_argument("--generated-at")
    result.add_argument("--output-dir", required=True, type=Path)
    return result


def main() -> int:
    args = parser().parse_args()
    try:
        bundle = build(args)
    except (OSError, ValueError, json.JSONDecodeError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1
    print(f"Verified RC bundle: {bundle}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
