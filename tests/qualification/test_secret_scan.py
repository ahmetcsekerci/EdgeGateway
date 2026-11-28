import importlib.util
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("secret_scan", ROOT / "scripts/security/check-secrets.py")
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class SecretScanTests(unittest.TestCase):
    def test_provider_keys_in_test_fixtures_are_not_exempt(self):
        key = "sk-" + "aB7_9kD2" * 4
        self.assertTrue(MODULE.scan_text("tests/fixture.cs", key))

    def test_demo_and_documented_placeholders_are_allowed(self):
        content = 'Password = "EdgeGatewayDemo!2026"; ApiKey = "' + "$" + '{DEEPSEEK_API_KEY}";'
        self.assertEqual([], MODULE.scan_text("src/Demo.cs", content))

    def test_unrecognised_high_entropy_api_key_is_reported(self):
        content = 'ApiKey = "' + "k9Yv2Pq6Rx3Lt8Wz4Nc7Hs5Dm" + '";'
        self.assertTrue(MODULE.scan_text("settings.json", content))

    def test_real_credential_urls_are_reported_but_example_urls_are_not(self):
        self.assertTrue(MODULE.scan_text("settings", "https://" + "service:private-password@" + "collector.internal"))
        self.assertEqual([], MODULE.scan_text("test", "https://user:password@collector.example"))

    def test_private_identity_paths_are_reported(self):
        self.assertTrue(MODULE.sensitive_path(".env.production"))
        self.assertTrue(MODULE.sensitive_path("private/signing.key"))
        self.assertFalse(MODULE.sensitive_path(".env.example"))


if __name__ == "__main__":
    unittest.main()
