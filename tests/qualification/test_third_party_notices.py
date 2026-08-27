from __future__ import annotations

import importlib.util
import json
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "scripts" / "release" / "generate-third-party-notices.py"
SPEC = importlib.util.spec_from_file_location("third_party_notices", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)
DIGEST = "sha256:" + "a" * 64


class ThirdPartyNoticesTests(unittest.TestCase):
    def write_sbom(self, directory: str, packages: list[dict], relationships: list[dict] | None = None) -> Path:
        path = Path(directory) / "sbom.json"
        path.write_text(json.dumps({
            "spdxVersion": "SPDX-2.3",
            "documentNamespace": "https://example.invalid/sbom/release-1",
            "packages": packages,
            "relationships": relationships or [],
        }), encoding="utf-8")
        return path

    def test_output_is_deterministic_and_bound_to_digest_and_sbom(self):
        with tempfile.TemporaryDirectory() as directory:
            sbom = self.write_sbom(directory, [
                {"SPDXID": "SPDXRef-B", "name": "zlib", "versionInfo": "1.3", "licenseDeclared": "Zlib"},
                {"SPDXID": "SPDXRef-A", "name": "alpha", "versionInfo": "2", "licenseConcluded": "MIT", "supplier": "Organization: Example"},
            ])
            first, errors = MODULE.generate(sbom, DIGEST, "1.2.3")
            second, repeated_errors = MODULE.generate(sbom, DIGEST, "1.2.3")

        self.assertEqual([], errors)
        self.assertEqual([], repeated_errors)
        self.assertEqual(first, second)
        self.assertIn(DIGEST, first)
        self.assertLess(first.index("Package: alpha"), first.index("Package: zlib"))

    def test_unknown_and_custom_licences_fail_without_review(self):
        with tempfile.TemporaryDirectory() as directory:
            sbom = self.write_sbom(directory, [
                {"SPDXID": "SPDXRef-Unknown", "name": "unknown", "licenseDeclared": "NOASSERTION"},
                {"SPDXID": "SPDXRef-Custom", "name": "custom", "versionInfo": "1", "licenseDeclared": "LicenseRef-Vendor"},
            ])
            _, errors = MODULE.generate(sbom, DIGEST, "1")

        self.assertEqual(2, len(errors))

    def test_first_party_described_package_is_not_a_third_party_notice(self):
        with tempfile.TemporaryDirectory() as directory:
            sbom = self.write_sbom(directory, [
                {"SPDXID": "SPDXRef-Image", "name": "edgegateway", "licenseDeclared": "NOASSERTION"},
                {"SPDXID": "SPDXRef-Lib", "name": "library", "licenseDeclared": "Apache-2.0"},
            ], [{
                "spdxElementId": "SPDXRef-DOCUMENT",
                "relationshipType": "DESCRIBES",
                "relatedSpdxElement": "SPDXRef-Image",
            }])
            notices, errors = MODULE.generate(sbom, DIGEST, "1")

        self.assertEqual([], errors)
        self.assertNotIn("Package: edgegateway", notices)
        self.assertIn("Package: library", notices)

    def test_explicit_review_is_auditable_and_invalid_digest_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            sbom = self.write_sbom(directory, [
                {"SPDXID": "SPDXRef-Unknown", "name": "unknown", "versionInfo": "1", "licenseDeclared": "NOASSERTION"},
            ])
            reviews = Path(directory) / "reviews.json"
            reviews.write_text(json.dumps({"reviews": {
                "SPDXRef-Unknown": {"approved": True, "reason": "Vendor terms archived", "approvedBy": "release-owner"},
            }}), encoding="utf-8")
            notices, errors = MODULE.generate(sbom, DIGEST, "1", reviews)
            with self.assertRaises(ValueError):
                MODULE.generate(sbom, "latest", "1", reviews)

        self.assertEqual([], errors)
        self.assertIn("Vendor terms archived (approved by release-owner)", notices)


if __name__ == "__main__":
    unittest.main()
