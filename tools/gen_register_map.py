#!/usr/bin/env python3
"""Generate docs/modbus_register_map.json from the canonical plant tag catalog.

The EdgeGateway Modbus discovery scanner reads this map so that probing register
40001 auto-assigns the human-readable Tag ID `EM_VOLTAGE_L1` with its description,
unit and raw→engineering scaling — instead of a generic `HR40001`.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(ROOT, "simulator", "plant"))

from tag_catalog import by_protocol  # noqa: E402

out = {}
for t in by_protocol("modbus"):
    scale = t.get("scale", 1.0)
    out[str(t["reg"])] = {
        "tagId": t["tag_id"],
        "name": t["tag_id"],
        "description": t["desc"],
        "unit": t["unit"],
        "dataType": t["dtype"],
        "scale": scale,
        "rawMin": 0,
        "rawMax": 65535,
        "scaledMin": 0,
        "scaledMax": round(65535 * scale, 4),
    }

dest = os.path.join(ROOT, "docs", "modbus_register_map.json")
os.makedirs(os.path.dirname(dest), exist_ok=True)
with open(dest, "w") as f:
    json.dump(out, f, indent=2)
    f.write("\n")
print(f"wrote {dest} ({len(out)} registers)")
