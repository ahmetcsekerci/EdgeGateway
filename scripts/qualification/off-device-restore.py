#!/usr/bin/env python3
"""Copy and independently verify an EdgeGateway backup on separate storage."""
import argparse, hashlib, json, shutil, sqlite3, time
from pathlib import Path

def sha256(path):
    digest=hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024*1024), b""): digest.update(block)
    return digest.hexdigest()

def main():
    p=argparse.ArgumentParser(); p.add_argument("backup",type=Path); p.add_argument("--destination",type=Path,required=True); a=p.parse_args()
    source=a.backup.resolve(); sidecar=Path(str(source)+".metadata.json")
    if not source.is_file() or not sidecar.is_file(): raise SystemExit("Backup and matching .metadata.json are required")
    meta=json.loads(sidecar.read_text()); expected=meta.get("sha256") or meta.get("Sha256")
    if not expected or sha256(source).lower()!=expected.lower(): raise SystemExit("Source SHA-256 does not match metadata")
    a.destination.mkdir(parents=True,exist_ok=True); target=a.destination/source.name; target_meta=Path(str(target)+".metadata.json")
    shutil.copy2(source,target); shutil.copy2(sidecar,target_meta)
    started=time.monotonic()
    if sha256(target).lower()!=expected.lower(): raise SystemExit("Transferred SHA-256 does not match metadata")
    con=sqlite3.connect(f"file:{target}?mode=ro",uri=True)
    try:
        quick=con.execute("PRAGMA quick_check").fetchone()[0]
        tables=con.execute("SELECT count(*) FROM sqlite_master WHERE type='table'").fetchone()[0]
        tags=con.execute("SELECT count(*) FROM Tags").fetchone()[0] if con.execute("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='Tags'").fetchone()[0] else None
    finally: con.close()
    if str(quick).lower()!="ok" or tables<1: raise SystemExit(f"Independent SQLite validation failed: {quick}")
    evidence={"pass":True,"source":str(source),"restoredCopy":str(target),"sha256":expected.lower(),"sizeBytes":target.stat().st_size,"quickCheck":quick,"tableCount":tables,"tagCount":tags,"observedRtoSeconds":round(time.monotonic()-started,3)}
    out=a.destination/"off-device-restore-evidence.json"; out.write_text(json.dumps(evidence,indent=2)+"\n"); print(out); return 0
if __name__=="__main__": raise SystemExit(main())
