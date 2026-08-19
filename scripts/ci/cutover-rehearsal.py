#!/usr/bin/env python3
"""Controlled brownfield cutover qualification.

Consumes the migration evidence emitted by migration-shadow-smoke.py. The rehearsal
exercises approvals/checklists/rollback/acceptance only; EdgeGateway never issues a PLC
or process-control authority command.
"""

import json
import os
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timedelta, timezone

BASE = os.environ.get("EDGE_BASE", "http://127.0.0.1:8080")
USER = os.environ.get("JWT_USERNAME", "ci-admin")
PASSWORD = os.environ.get("JWT_PASSWORD", "ci-password-not-for-production")
EVIDENCE_PATH = os.environ.get("EDGE_MIGRATION_EVIDENCE", "/tmp/edge-migration-shadow.json")

PRE_ITEMS = [
    "legacy-backup", "edge-recovery", "time-sync", "network-path",
    "operator-briefing", "authority-procedure", "rollback-owner",
]
POST_ITEMS = [
    "process-values", "alarm-path", "operator-runtime", "historian-routes",
    "maintenance-health",
]


def request(method, path, body=None, token=None, timeout=60):
    data = None if body is None else json.dumps(body).encode()
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as response:
            raw = response.read()
            return response.status, json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        raw = exc.read().decode(errors="replace")
        raise RuntimeError(f"{method} {path} -> {exc.code}: {raw}") from exc


def login():
    _, payload = request("POST", "/api/auth/login", {"username": USER, "password": PASSWORD})
    return payload["token"]


def enum_is(value, numeric, name):
    return value == numeric or str(value).lower() == name.lower()


def normalize_list(payload):
    if isinstance(payload, list):
        return payload
    if isinstance(payload, dict):
        return payload.get("items") or payload.get("snapshots") or []
    return []


def refresh_reference(token, project_id, tag_id, legacy_tag):
    deadline = time.time() + 60
    last = None
    while time.time() < deadline:
        _, payload = request("GET", "/api/monitoring/snapshots", token=token)
        for item in normalize_list(payload):
            current_id = str(item.get("tagId") or item.get("TagId") or "")
            value = item.get("value", item.get("Value"))
            if current_id == tag_id and isinstance(value, (int, float)):
                stamp = datetime.now(timezone.utc).isoformat().replace("+00:00", "Z")
                request(
                    "POST",
                    f"/api/migrations/{project_id}/reference-samples",
                    {"samples": [{
                        "legacyTag": legacy_tag,
                        "value": float(value),
                        "timestamp": stamp,
                        "quality": "Good",
                    }]},
                    token,
                )
                _, parity = request("GET", f"/api/migrations/{project_id}/parity", token=token)
                last = parity
                if parity.get("meetsCutoverGate") is True:
                    return parity
        time.sleep(1)
    raise RuntimeError(f"Could not refresh passing parity before cutover transition: {last}")


def create_plan(token, project_id, suffix):
    now = datetime.now(timezone.utc)
    _, plan = request(
        "POST",
        f"/api/migrations/{project_id}/cutover/",
        {
            "responsibleEngineer": "CI qualification engineer",
            "changeTicket": f"CI-RC1-{suffix}",
            "plannedWindowStartUtc": (now - timedelta(minutes=2)).isoformat().replace("+00:00", "Z"),
            "plannedWindowEndUtc": (now + timedelta(minutes=20)).isoformat().replace("+00:00", "Z"),
            "externalAuthorityTransferProcedure": (
                "CI rehearsal only: an engineer records that an external field authority-transfer "
                "procedure would be executed; EdgeGateway must issue no PLC authority command."
            ),
            "rollbackPlan": (
                "CI rehearsal rollback: keep the incumbent supervisory system authoritative and "
                "record rollback evidence without issuing a PLC control-authority command."
            ),
        },
        token,
    )
    assert enum_is(plan["state"], 0, "Draft"), plan
    return plan


def complete_items(token, project_id, items, note):
    for item_id in items:
        _, plan = request(
            "PUT",
            f"/api/migrations/{project_id}/cutover/checklist/{item_id}",
            {"completed": True, "note": note},
            token,
        )
    return plan


def qualify_to_post_cutover(token, project_id, tag_id, legacy_tag, suffix):
    create_plan(token, project_id, suffix)
    refresh_reference(token, project_id, tag_id, legacy_tag)
    _, plan = request("POST", f"/api/migrations/{project_id}/cutover/qualify", {}, token)
    assert enum_is(plan["state"], 1, "ShadowQualified"), plan
    complete_items(token, project_id, PRE_ITEMS, "CI prerequisite evidence recorded for orchestration qualification.")
    refresh_reference(token, project_id, tag_id, legacy_tag)
    _, plan = request("POST", f"/api/migrations/{project_id}/cutover/ready", {}, token)
    assert enum_is(plan["state"], 2, "ReadyForApproval"), plan
    refresh_reference(token, project_id, tag_id, legacy_tag)
    _, plan = request("POST", f"/api/migrations/{project_id}/cutover/approve", {}, token)
    assert enum_is(plan["state"], 3, "Approved"), plan
    refresh_reference(token, project_id, tag_id, legacy_tag)
    _, plan = request("POST", f"/api/migrations/{project_id}/cutover/start", {}, token)
    assert enum_is(plan["state"], 4, "CutoverInProgress"), plan
    _, plan = request(
        "POST",
        f"/api/migrations/{project_id}/cutover/confirm-authority-transfer",
        {"note": "CI rehearsal confirmation only; no physical PLC/control authority command was issued."},
        token,
    )
    assert enum_is(plan["state"], 5, "PostCutoverValidation"), plan
    return plan


def main():
    with open(EVIDENCE_PATH, "r", encoding="utf-8") as handle:
        evidence = json.load(handle)
    project_id = evidence["projectId"]
    tag_id = evidence["tagId"]
    legacy_tag = evidence["legacyTag"]
    token = login()

    # Path A: prove rollback remains possible after external-transfer confirmation.
    qualify_to_post_cutover(token, project_id, tag_id, legacy_tag, "ROLLBACK")
    _, rolled_back = request(
        "POST",
        f"/api/migrations/{project_id}/cutover/rollback",
        {"reason": "CI qualification intentionally exercises the documented external rollback path."},
        token,
    )
    assert enum_is(rolled_back["state"], 7, "RolledBack"), rolled_back
    _, project = request("GET", f"/api/migrations/{project_id}", token=token)
    assert enum_is(project["state"], 1, "Shadow"), project

    # Path B: create a fresh controlled plan, then complete post-cutover evidence and accept.
    qualify_to_post_cutover(token, project_id, tag_id, legacy_tag, "ACCEPT")
    complete_items(token, project_id, POST_ITEMS, "CI post-cutover verification evidence recorded.")
    _, accepted = request("POST", f"/api/migrations/{project_id}/cutover/accept", {}, token)
    assert enum_is(accepted["state"], 6, "Accepted"), accepted
    _, project = request("GET", f"/api/migrations/{project_id}", token=token)
    assert enum_is(project["state"], 3, "Approved"), project

    _, events = request("GET", f"/api/migrations/{project_id}/cutover/events", token=token)
    actions = {event.get("action") for event in events}
    required = {"Created", "ShadowQualified", "ReadyForApproval", "Approved", "CutoverStarted",
                "ExternalAuthorityTransferConfirmed", "Accepted"}
    if not required <= actions:
        raise RuntimeError(f"Cutover audit trail is incomplete: missing {sorted(required - actions)}")

    print(json.dumps({
        "projectId": project_id,
        "rollbackState": rolled_back["state"],
        "acceptedState": accepted["state"],
        "eventCount": len(events),
    }))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"Cutover rehearsal failed: {exc}", file=sys.stderr)
        sys.exit(1)
