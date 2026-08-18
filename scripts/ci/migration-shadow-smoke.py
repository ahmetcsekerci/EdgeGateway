#!/usr/bin/env python3
"""Runtime qualification for Phase 2A brownfield shadow validation."""

import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timezone

BASE = os.environ.get("EDGE_BASE", "http://127.0.0.1:8080")
USER = os.environ.get("JWT_USERNAME", "ci-admin")
PASSWORD = os.environ.get("JWT_PASSWORD", "ci-password-not-for-production")
CONNECTION_ID = "p20-shadow-modbus"


def request(method, path, body=None, token=None):
    data = None if body is None else json.dumps(body).encode()
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=45) as response:
            raw = response.read()
            return response.status, json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        raw = exc.read().decode(errors="replace")
        raise RuntimeError(f"{method} {path} -> {exc.code}: {raw}") from exc


def wait_ready(timeout=120):
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with urllib.request.urlopen(BASE + "/health/ready", timeout=3) as response:
                if response.status == 200:
                    return
        except Exception:
            pass
        time.sleep(2)
    raise RuntimeError("Gateway did not return to ready state.")


def login():
    _, payload = request("POST", "/api/auth/login", {"username": USER, "password": PASSWORD})
    return payload["token"]


def normalize_list(payload):
    if isinstance(payload, list):
        return payload
    if isinstance(payload, dict):
        for key in ("items", "snapshots", "tags"):
            if isinstance(payload.get(key), list):
                return payload[key]
    return []


def quality_good(value):
    if value is None:
        return False
    if isinstance(value, str):
        return value.lower() == "good" or value == "0"
    return value == 0


def state_is_shadow(value):
    # MigrationProjectState.Shadow currently serializes as numeric enum value 1.
    return value == 1 or str(value).lower() == "shadow"


def choose_live_tag(token, timeout=90):
    deadline = time.time() + timeout
    while time.time() < deadline:
        _, snapshots_payload = request("GET", "/api/monitoring/snapshots", token=token)
        snapshots = normalize_list(snapshots_payload)
        _, tags_payload = request("GET", "/api/tags/", token=token)
        tags = normalize_list(tags_payload)
        enabled = {
            str(t.get("tagId") or t.get("TagId")): t
            for t in tags
            if t.get("enabled", t.get("Enabled", True))
        }
        for snapshot in snapshots:
            tag_id = str(snapshot.get("tagId") or snapshot.get("TagId") or "")
            value = snapshot.get("value", snapshot.get("Value"))
            quality = snapshot.get("quality", snapshot.get("Quality"))
            if tag_id and tag_id in enabled and isinstance(value, (int, float)) and quality_good(quality):
                unit = enabled[tag_id].get("unit", enabled[tag_id].get("Unit", "")) or ""
                return tag_id, float(value), str(unit)
        time.sleep(2)
    raise RuntimeError("No enabled Good-quality live tag became available for migration qualification.")


def provision_reference_connection(token):
    """Create and commission one deterministic real Modbus path for this smoke."""
    request(
        "POST",
        "/api/adapters",
        {
            "id": CONNECTION_ID,
            "name": "P20 Shadow Modbus",
            "protocol": "ModbusTcp",
            "host": "plant-simulator",
            "port": 5020,
            "slaveId": 1,
            "pollingIntervalMs": 500,
            "enabled": True,
            "securityPolicy": "None",
            "authMode": "Anonymous",
            "topicFilter": "",
        },
        token,
    )

    discovery = None
    deadline = time.time() + 60
    while time.time() < deadline:
        try:
            _, discovery = request(
                "POST",
                "/api/tags/discover",
                {"adapterInstanceId": CONNECTION_ID},
                token,
            )
            if discovery.get("tags"):
                break
        except RuntimeError:
            pass
        time.sleep(2)

    tags = (discovery or {}).get("tags", [])
    numeric_types = {
        "float", "double", "int16", "uint16", "int32", "uint32", "int64", "uint64",
    }
    selected = [
        tag for tag in tags
        if str(tag.get("dataType", "")).lower() in numeric_types
        and tag.get("adapterInstance") == CONNECTION_ID
    ][:1]
    if not selected:
        raise RuntimeError(f"{CONNECTION_ID} discovery produced no numeric tag: {discovery}")

    _, imported = request(
        "POST",
        "/api/tags/discover/import",
        {"adapterInstanceId": CONNECTION_ID, "tags": selected},
        token,
    )
    if imported.get("imported", 0) < 1:
        raise RuntimeError(f"{CONNECTION_ID} canonical import did not apply: {imported}")

    deadline = time.time() + 90
    while time.time() < deadline:
        _, report = request("GET", f"/api/adapters/{CONNECTION_ID}/commissioning", token=token)
        if report.get("ready") and report.get("freshTagCount", 0) > 0:
            return
        time.sleep(2)
    raise RuntimeError(f"{CONNECTION_ID} never reached fresh Good commissioning state")


def wait_for_passing_parity(token, project_id, timeout=90):
    deadline = time.time() + timeout
    last = None
    while time.time() < deadline:
        _, last = request("GET", f"/api/migrations/{project_id}/parity", token=token)
        if (
            last.get("mappingCount") == 1
            and last.get("comparableCount") == 1
            and last.get("passingCount") == 1
            and last.get("coveragePercent") == 100
            and last.get("parityPercent") == 100
            and last.get("meetsCutoverGate") is True
        ):
            return last
        time.sleep(2)
    raise RuntimeError(f"Parity did not recover to passing state: {last}")


def main():
    wait_ready()
    token = login()
    provision_reference_connection(token)
    tag_id, reference_value, unit = choose_live_tag(token)
    stamp = int(time.time())

    _, project = request(
        "POST",
        "/api/migrations/",
        {
            "name": f"CI Brownfield Shadow {stamp}",
            "sourceSystem": "Legacy SCADA CI reference",
            "scope": "Runtime qualification",
            "requiredParityPercent": 99.5,
            "requiredCoveragePercent": 100.0,
        },
        token,
    )
    project_id = project["id"]
    legacy_tag = f"LEGACY.CI.{stamp}"

    request(
        "PUT",
        f"/api/migrations/{project_id}/mappings",
        {
            "mappings": [
                {
                    "legacyTag": legacy_tag,
                    "edgeTagId": tag_id,
                    # The simulator can move between snapshot selection and report generation.
                    # This tolerance qualifies runtime plumbing/persistence, not metrology accuracy.
                    "absoluteTolerance": 1_000_000.0,
                    "relativeTolerancePercent": 100.0,
                    "maxAgeSeconds": 30,
                    "enabled": True,
                    "engineeringUnit": unit,
                }
            ]
        },
        token,
    )
    _, shadow = request("POST", f"/api/migrations/{project_id}/start-shadow", {}, token)
    assert state_is_shadow(shadow["state"]), shadow

    now = datetime.now(timezone.utc).isoformat().replace("+00:00", "Z")
    _, accepted = request(
        "POST",
        f"/api/migrations/{project_id}/reference-samples",
        {
            "samples": [
                {
                    "legacyTag": legacy_tag,
                    "value": reference_value,
                    "timestamp": now,
                    "quality": "Good",
                }
            ]
        },
        token,
    )
    assert accepted["accepted"] == 1, accepted
    wait_for_passing_parity(token, project_id)

    # Prove project, mapping, reference sample and protocol binding survive a real process restart.
    subprocess.run(["docker", "compose", "restart", "edge-gateway"], check=True)
    wait_ready()
    token = login()
    _, persisted = request("GET", f"/api/migrations/{project_id}", token=token)
    assert persisted["id"] == project_id, persisted
    assert state_is_shadow(persisted["state"]), persisted
    _, mappings = request("GET", f"/api/migrations/{project_id}/mappings", token=token)
    assert len(mappings) == 1 and mappings[0]["edgeTagId"] == tag_id, mappings
    wait_for_passing_parity(token, project_id)

    print(json.dumps({"projectId": project_id, "tagId": tag_id, "legacyTag": legacy_tag}))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"Migration shadow smoke failed: {exc}", file=sys.stderr)
        sys.exit(1)
