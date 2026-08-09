#!/usr/bin/env python3
"""Generate docs/Plant_Tag_Master_Import.xlsx from the canonical plant tag catalog.

A fully-populated master import template with all 61 plant tags, ready to import
via the EdgeGateway UI "Import Excel" button. Column order matches the importer:
tagId, name, description, address, unit, dataType, protocol, adapterInstance,
scanRateMs, deadband, rawMin, rawMax, scaledMin, scaledMax, writable, enabled.
"""
import os
import sys

from openpyxl import Workbook
from openpyxl.styles import Font, PatternFill, Alignment

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(ROOT, "simulator", "plant"))

from tag_catalog import TAGS  # noqa: E402

OPCUA_NS_INDEX = 2  # asyncua registers the single custom namespace at ns=2

HEADERS = [
    "tagId", "name", "description", "address", "unit", "dataType",
    "protocol", "adapterInstance", "scanRateMs", "deadband",
    "rawMin", "rawMax", "scaledMin", "scaledMax", "writable", "enabled",
]

ADAPTER = {"opcua": "opcua-primary", "modbus": "modbus-primary", "mqtt": "mqtt-primary"}


def row_for(t):
    proto = t["protocol"]
    if proto == "opcua":
        address = f"ns={OPCUA_NS_INDEX};s={t['tag_id']}"
        raw_min = raw_max = scaled_min = scaled_max = None
    elif proto == "modbus":
        address = str(t["reg"])
        scale = t.get("scale", 1.0)
        raw_min, raw_max = 0, 65535
        scaled_min, scaled_max = 0, round(65535 * scale, 4)
    else:  # mqtt
        address = t["tag_id"]
        raw_min = raw_max = scaled_min = scaled_max = None
    return [
        t["tag_id"], t["tag_id"], t["desc"], address, t["unit"], t["dtype"],
        proto, ADAPTER[proto], 0, 0,
        raw_min, raw_max, scaled_min, scaled_max, False, True,
    ]


wb = Workbook()
ws = wb.active
ws.title = "Plant Tags"

header_fill = PatternFill("solid", fgColor="1F4E78")
header_font = Font(bold=True, color="FFFFFF")
ws.append(HEADERS)
for cell in ws[1]:
    cell.fill = header_fill
    cell.font = header_font
    cell.alignment = Alignment(horizontal="center")

for t in TAGS:
    ws.append(row_for(t))

widths = [34, 34, 40, 40, 8, 8, 9, 16, 10, 9, 8, 8, 9, 10, 8, 8]
for i, w in enumerate(widths, start=1):
    ws.column_dimensions[chr(64 + i) if i <= 26 else "A" + chr(64 + i - 26)].width = w

ws.freeze_panes = "A2"

dest = os.path.join(ROOT, "docs", "Plant_Tag_Master_Import.xlsx")
os.makedirs(os.path.dirname(dest), exist_ok=True)
wb.save(dest)
print(f"wrote {dest} ({len(TAGS)} tags)")
