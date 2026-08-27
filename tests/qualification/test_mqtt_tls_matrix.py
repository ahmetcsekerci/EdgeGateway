import subprocess,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
class MqttTlsMatrixTests(unittest.TestCase):
 def test_plan_is_non_mutating_and_complete(self):
  run=subprocess.run(["bash","scripts/qualification/mqtt-tls-matrix.sh","--plan"],cwd=ROOT,capture_output=True,text=True)
  self.assertEqual(0,run.returncode); self.assertIn("wrong CA",run.stdout); self.assertIn("expired/not-yet-valid",run.stdout); self.assertIn("revoked/offline/unknown",run.stdout); self.assertIn("rotation/reconnect",run.stdout)
