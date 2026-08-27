import importlib.util
import json
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "scripts" / "ci" / "commercial-policy-gate.py"
SPEC = importlib.util.spec_from_file_location("commercial_policy_gate", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class CommercialPolicyGateTests(unittest.TestCase):
    def test_repository_policy_baseline_is_complete(self):
        self.assertEqual([], MODULE.validate_baseline(ROOT))

    def test_unapproved_commercial_manifest_fails_closed(self):
        with tempfile.TemporaryDirectory() as directory:
            manifest = Path(directory) / "approval.json"
            manifest.write_text(json.dumps({"releaseDigest": "latest"}), encoding="utf-8")
            errors = MODULE.validate_commercial_manifest(ROOT, manifest)

        self.assertTrue(any("releaseDigest" in error for error in errors))
        self.assertTrue(any("licenseApproved" in error for error in errors))
        self.assertTrue(any("licenseDocument" in error for error in errors))


if __name__ == "__main__":
    unittest.main()
