import subprocess
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


class SecurityNegativeSmokeTests(unittest.TestCase):
    def test_plan_is_non_mutating_and_covers_abuse_boundaries(self):
        run = subprocess.run(["bash", "scripts/qualification/security-negative-smoke.sh", "--plan"], cwd=ROOT, capture_output=True, text=True)
        self.assertEqual(0, run.returncode)
        for expected in ("admin/API denial", "invalid bearer", "forwarding-header spoof", "hostile CORS", "TRACE", "traversal", "security headers"):
            self.assertIn(expected, run.stdout)


if __name__ == "__main__":
    unittest.main()
