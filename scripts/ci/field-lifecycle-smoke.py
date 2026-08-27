#!/usr/bin/env python3
"""Qualify field-readiness evidence and dependency-aware manual retirement."""

import json
import os
import sys
import time
import urllib.error
import urllib.request

BASE = os.environ.get("EDGE_BASE", "http://127.0.0.1:8080")
USER = os.environ.get("JWT_USERNAME", "ci-admin")
PASSWORD = os.environ.get("JWT_PASSWORD", "ci-password-not-for-production")


def request(method, path, body=None, token=None, allow_status=()):
    data = None if body is None else json.dumps(body).encode()
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=60) as response:
            raw = response.read()
            return response.status, json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        raw = exc.read().decode(errors="replace")
        if exc.code in allow_status:
            try:
                payload = json.loads(raw) if raw else None
            except Exception:
                payload = raw
            return exc.code, payload
        raise RuntimeError(f"{method} {path} -> {exc.code}: {raw}") from exc


def login():
    _, payload = request("POST", "/api/auth/login", {"username": USER, "password": PASSWORD})
    return payload["token"]


def main():
    token = login()

    # A real SQLite backup creates integrity metadata; field readiness must consume that
    # same evidence rather than merely checking that a .db filename exists.
    _, backup = request("POST", "/api/admin/backup", token=token)
    backup_name = backup.get("fileName")
    if not backup_name or backup.get("verified") is not True or not backup.get("sha256"):
        raise RuntimeError(f"Backup endpoint returned no verified artifact identity: {backup}")

    # Application liveness precedes asynchronous protocol reconnection. Wait for the
    # actual field gate so a transient Stopped/Degraded adapter cannot be reported as
    # the final release result after restart-bound activation.
    deadline = time.time() + 120
    readiness = None
    while time.time() < deadline:
        _, readiness = request("GET", "/api/system/field-readiness", token=token)
        if readiness.get("ready") is True:
            break
        time.sleep(2)
    if readiness is None or readiness.get("ready") is not True:
        raise RuntimeError(f"Field readiness did not converge after activation: {readiness}")
    if readiness.get("databaseHealthy") is not True:
        raise RuntimeError(f"Field readiness reports an unhealthy live database: {readiness}")
    if not readiness.get("latestVerifiedBackup"):
        raise RuntimeError(f"Field readiness did not discover verified backup evidence: {readiness}")
    if readiness.get("pendingRecovery") or readiness.get("pendingConfigurationActivation") or readiness.get("interruptedConfigurationTransaction"):
        raise RuntimeError(f"Field readiness sees unfinished recovery/configuration work: {readiness}")

    _, trust = request("GET", "/api/admin/security/trust", token=token)
    if "ready" not in trust or "opcUaCertificates" not in trust or "configurationPackageTrustedKeys" not in trust:
        raise RuntimeError(f"Field security snapshot is incomplete: {trust}")

    _, tags = request("GET", "/api/tags/", token=token)
    tag_id = next((str(x.get("tagId")) for x in tags if x.get("tagId")), None)
    if not tag_id:
        raise RuntimeError("Retirement fixture requires at least one canonical tag selection.")

    # A disabled route with a valid canonical selection is a safe disposable fixture:
    # validation is real, but the northbound worker never attempts the invalid test host.
    # DataRouteType uses the default numeric JSON enum contract; HttpStoreAndForward=0.
    route_id = f"ci-retire-{int(time.time())}"
    route = {
        "id": route_id,
        "name": "CI retirement fixture",
        "type": 0,
        "enabled": False,
        "destination": "http://example.invalid/edgegateway-ci",
        "useTls": False,
        "qos": 0,
        "retain": False,
        "topicTemplate": "edgegateway/ci/{tagId}",
        "tagIds": [tag_id],
        "deviceIds": [],
        "assetIds": [],
        "semanticRoles": [],
        "mappings": {},
        "maxBatchSize": 100,
        "maxBacklog": 1000,
        "retrySeconds": 5,
        "configurationVersion": 1,
    }
    _, created = request("POST", "/api/data-routes", route, token)
    if created.get("id") != route_id:
        raise RuntimeError(f"Could not create retirement fixture: {created}")

    _, analysis = request(
        "POST",
        "/api/admin/retirement/analyze",
        {"domain": "dataRoutes", "identity": route_id},
        token,
    )
    if not analysis.get("exists") or not analysis.get("canRetireImmediately") or analysis.get("requiresSignedDeployment"):
        raise RuntimeError(f"Unexpected retirement impact analysis: {analysis}")
    token_value = analysis.get("analysisToken", "")
    if len(token_value) != 64:
        raise RuntimeError(f"Retirement analysis did not produce a SHA-256 review token: {analysis}")

    status, rejected = request(
        "POST",
        "/api/admin/retirement/retire",
        {
            "domain": "dataRoutes",
            "identity": route_id,
            "analysisToken": "0" * 64,
            "reason": "CI intentionally verifies stale or forged approval rejection.",
        },
        token,
        allow_status=(409,),
    )
    if status != 409:
        raise RuntimeError(f"Forged retirement approval token was not rejected: {status} {rejected}")

    _, retired = request(
        "POST",
        "/api/admin/retirement/retire",
        {
            "domain": "dataRoutes",
            "identity": route_id,
            "analysisToken": token_value,
            "reason": "RC1 dependency-aware retirement qualification fixture.",
        },
        token,
    )
    if retired.get("identity") != route_id:
        raise RuntimeError(f"Retirement result identity mismatch: {retired}")

    _, routes = request("GET", "/api/data-routes", token=token)
    physical = next((x for x in routes if x.get("id") == route_id), None)
    if physical is None or physical.get("enabled") is not False:
        raise RuntimeError("Retired route was hard-deleted or remained enabled; history-preserving semantics failed.")
    _, history = request("GET", "/api/admin/retirement/history", token=token)
    if not any(x.get("domain") == "dataRoutes" and x.get("identity") == route_id for x in history):
        raise RuntimeError(f"Retirement audit history is missing {route_id}: {history}")

    print(json.dumps({
        "backup": backup_name,
        "readinessReady": readiness.get("ready"),
        "readinessBlockers": readiness.get("blockers", []),
        "securityReady": trust.get("ready"),
        "retiredRoute": route_id,
    }))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"Field lifecycle smoke failed: {exc}", file=sys.stderr)
        sys.exit(1)
