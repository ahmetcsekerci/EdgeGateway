import subprocess
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


class OpcUaSecureMatrixTests(unittest.TestCase):
    def test_plan_is_non_mutating_and_complete(self):
        run = subprocess.run(
            ["bash", "scripts/qualification/opcua-secure-matrix.sh", "--plan"],
            cwd=ROOT, capture_output=True, text=True)
        self.assertEqual(0, run.returncode)
        for expected in ("Basic256Sha256/SignAndEncrypt", "pinned server certificate", "browse", "write/read", "history", "wrong-certificate", "rotation and reconnect"):
            self.assertIn(expected, run.stdout)


if __name__ == "__main__":
    unittest.main()
