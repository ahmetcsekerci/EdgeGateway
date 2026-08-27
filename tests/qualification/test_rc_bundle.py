from __future__ import annotations

import importlib.util
import json
import tempfile
import unittest
import zipfile
from argparse import Namespace
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "scripts" / "release" / "build-rc-bundle.py"
SPEC = importlib.util.spec_from_file_location("rc_bundle", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)
DIGEST = "sha256:" + "a" * 64


class RcBundleTests(unittest.TestCase):
    def fixture(self, directory: str) -> Namespace:
        root = Path(directory)
        sbom = root / "sbom.json"
        sbom.write_text('{"spdxVersion":"SPDX-2.3"}\n', encoding="utf-8")
        notices = root / "notices.txt"
        notices.write_text(f"Release image digest: {DIGEST}\nSPDX SBOM SHA-256: {MODULE.sha256(sbom)}\n", encoding="utf-8")
        notes = root / "notes.md"; notes.write_text("# EdgeGateway 1.2.3\n", encoding="utf-8")
        rollback = root / "rollback.md"; rollback.write_text("rollback\n", encoding="utf-8")
        platform = root / "platform.md"; platform.write_text("linux\n", encoding="utf-8")
        lifecycle = root / "lifecycle.md"; lifecycle.write_text("stable\n", encoding="utf-8")
        return Namespace(
            version="1.2.3", channel="Stable", release_date="2026-08-27", support_end="2027-08-27",
            image_ref=f"ghcr.io/example/edgegateway@{DIGEST}", source_sha="b" * 40,
            provenance_ref="github-attestation:example", sbom=sbom, notices=notices,
            release_notes=notes, rollback=rollback, platform=platform, lifecycle=lifecycle,
            generated_at="2026-08-27T00:00:00+00:00", output_dir=root / "rc",
        )

    def test_bundle_contains_hash_verified_manifest_and_required_artefacts(self):
        with tempfile.TemporaryDirectory() as directory:
            args = self.fixture(directory)
            bundle = MODULE.build(args)
            manifest = json.loads((args.output_dir / "release-manifest.json").read_text(encoding="utf-8"))
            with zipfile.ZipFile(bundle) as archive:
                names = set(archive.namelist())

            self.assertEqual(args.image_ref, manifest["imageReference"])
            self.assertEqual(6, len(manifest["artefacts"]))
            self.assertIn("release-manifest.json", names)
            self.assertIn("artefacts/THIRD-PARTY-NOTICES.txt", names)

    def test_bundle_is_byte_deterministic_for_same_inputs(self):
        with tempfile.TemporaryDirectory() as directory:
            args = self.fixture(directory)
            first = MODULE.build(args).read_bytes()
            second = MODULE.build(args).read_bytes()
            self.assertEqual(first, second)

    def test_mismatched_notices_and_short_support_window_fail_closed(self):
        with tempfile.TemporaryDirectory() as directory:
            args = self.fixture(directory)
            args.notices.write_text("wrong release\n", encoding="utf-8")
            args.support_end = "2026-09-01"
            errors = MODULE.validate(args)

            self.assertTrue(any("not bound" in error for error in errors))
            self.assertTrue(any("at least 12 months" in error for error in errors))


if __name__ == "__main__":
    unittest.main()
