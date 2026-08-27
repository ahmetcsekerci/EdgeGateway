import os,subprocess,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
class HaSatTests(unittest.TestCase):
 def test_plan_and_safety_lock(self):
  plan=subprocess.run(["bash","scripts/qualification/ha-sat.sh","--plan"],cwd=ROOT,capture_output=True,text=True);self.assertEqual(0,plan.returncode);self.assertIn("reverse takeover",plan.stdout)
  denied=subprocess.run(["bash","scripts/qualification/ha-sat.sh"],cwd=ROOT,env={**os.environ,"COMPOSE_PROJECT_NAME":"test"},capture_output=True,text=True);self.assertNotEqual(0,denied.returncode);self.assertIn("HA_SAT_FAULT_INJECTION",denied.stderr)
