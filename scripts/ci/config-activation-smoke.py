#!/usr/bin/env python3
"""Qualify restart-bound signed configuration activation on a disposable CI volume."""

import json
import os
import sys
import time
import urllib.error
import urllib.request

BASE = os.environ.get("EDGE_BASE", "http://127.0.0.1:8080")
USER = os.environ.get("JWT_USERNAME", "ci-admin")
PASSWORD = os.environ.get("JWT_PASSWORD", "ci-password-not-for-production")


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


def wait_ready(timeout=180):
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with urllib.request.urlopen(BASE + "/health/ready", timeout=3) as response:
                if response.status == 200:
                    return
        except Exception:
            pass
        time.sleep(2)
    raise RuntimeError("Gateway did not restart to ready after queued configuration activation.")


def login():
    _, payload = request("POST", "/api/auth/login", {"username": USER, "password": PASSWORD})
    return payload["token"]


def main():
    wait_ready()
    token = login()
    _, before = request("GET", "/api/config", token=token)
    original_deadband = float(before["deadband"])

    package_id = f"ci-activation-{int(time.time())}"
    _, package = request(
        "POST",
        "/api/admin/configuration-packages/export",
        {"packageId": package_id, "version": "rc1", "siteProfile": "RC coordinated activation"},
        token,
    )

    # Create a harmless semantic drift AFTER the signed snapshot. The activation must
    # restore the signed deadband value through its restart-bound coordinated commit.
    changed_deadband = original_deadband + 0.125 if original_deadband < 1000 else original_deadband - 0.125
    changed = dict(before)
    changed["deadband"] = changed_deadband
    _, updated = request("PUT", "/api/config", changed, token)
    if abs(float(updated["deadband"]) - changed_deadband) > 1e-9:
        raise RuntimeError(f"Could not create live runtime drift: {updated}")

    _, preflight = request("POST", "/api/admin/configuration-packages/preflight", package, token)
    if preflight.get("accepted") is not True:
        raise RuntimeError(f"Signed baseline package no longer passes preflight: {preflight}")
    _, staged = request("POST", "/api/admin/configuration-packages/stage", package, token)
    if staged.get("staged") is not True:
        raise RuntimeError(f"Signed baseline package did not stage: {staged}")

    _, plan = request(
        "POST",
        "/api/admin/configuration-packages/apply-plan",
        {"packageId": package_id, "reason": "RC1 coordinated activation drift-reversion qualification"},
        token,
    )
    if plan.get("totalChanges", 0) < 1:
        raise RuntimeError(f"Apply plan did not observe the deliberate runtime drift: {plan}")
    runtime_domain = next((x for x in plan.get("domains", []) if x.get("domain") == "Runtime settings"), None)
    if not runtime_domain or runtime_domain.get("changedCount", 0) < 1:
        raise RuntimeError(f"Runtime domain drift was not represented in the reviewed plan: {plan}")

    # The endpoint returns the immutable activation request and then requests graceful
    # process shutdown. Compose restart:unless-stopped brings the same container back;
    # startup applies the signed candidate before product workers open SQLite.
    _, queued = request(
        "POST",
        "/api/admin/configuration-packages/apply-plan/queue-activation",
        {"planId": plan["planId"]},
        token,
    )
    if queued.get("planId") != plan["planId"]:
        raise RuntimeError(f"Unexpected activation request: {queued}")

    wait_ready()
    token = login()
    _, status = request("GET", "/api/admin/configuration-packages/activation-status", token=token)
    if status.get("phase") != "Activated" or not status.get("lastResult", {}).get("succeeded"):
        raise RuntimeError(f"Coordinated activation did not report success: {status}")
    _, after = request("GET", "/api/config", token=token)
    if abs(float(after["deadband"]) - original_deadband) > 1e-9:
        raise RuntimeError(
            f"Signed runtime value was not restored after activation: before={original_deadband}, after={after['deadband']}"
        )
    result = status["lastResult"]
    if not result.get("rollbackBackup"):
        raise RuntimeError(f"Successful activation did not retain rollback evidence: {status}")

    print(json.dumps({
        "packageId": package_id,
        "planId": plan["planId"],
        "originalDeadband": original_deadband,
        "driftDeadband": changed_deadband,
        "rollbackBackup": result.get("rollbackBackup"),
    }))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"Configuration activation smoke failed: {exc}", file=sys.stderr)
        sys.exit(1)
