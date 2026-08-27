import hashlib,json,sqlite3,subprocess,tempfile,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
class RestoreTest(unittest.TestCase):
 def test_verified_copy_opens_independently(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d); db=root/"edgegateway_test.db"; con=sqlite3.connect(db); con.execute("CREATE TABLE Tags(TagId TEXT)"); con.execute("INSERT INTO Tags VALUES('proof')"); con.commit(); con.close()
   meta={"formatVersion":2,"fileName":db.name,"sizeBytes":db.stat().st_size,"sha256":hashlib.sha256(db.read_bytes()).hexdigest()}; Path(str(db)+".metadata.json").write_text(json.dumps(meta))
   dest=root/"remote"; run=subprocess.run(["python3","scripts/qualification/off-device-restore.py",str(db),"--destination",str(dest)],cwd=ROOT,capture_output=True,text=True)
   self.assertEqual(0,run.returncode,run.stderr); evidence=json.loads((dest/"off-device-restore-evidence.json").read_text()); self.assertTrue(evidence["pass"]); self.assertEqual(1,evidence["tagCount"])
