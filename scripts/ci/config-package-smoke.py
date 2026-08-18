#!/usr/bin/env python3
"""P21 runtime qualification for signed portable configuration packages."""

import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request

BASE = os.environ.get("EDGE_BASE", "http://127.0.0.1:8080")
USER = os.environ.get("JWT_USERNAME", "ci-admin")
PASSWORD = os.environ.get("JWT_PASSWORD", "ci-password-not-for-production")
JWT_SECRET = os.environ.get("JWT_SECRET", "")


def request(method, path, body=None, token=None):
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
        raise RuntimeError(f"{method} {path} -> {exc.code}: {raw}") from exc


def wait_ready(timeout=150):
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with urllib.request.urlopen(BASE + "/health/ready", timeout=3) as response:
                if response.status == 200:
                    return
        except Exception:
            pass
        time.sleep(2)
    raise RuntimeError("Gateway did not reach ready state.")


def login():
    _, payload = request("POST", "/api/auth/login", {"username": USER, "password": PASSWORD})
    return payload["token"]


def assert_secret_free(configuration_json):
    payload = json.loads(configuration_json)
    forbidden_keys = {
        "password",
        "mqttpassword",
        "passwordencrypted",
        "jwtsecret",
        "jwtpassword",
        "apikey",
        "deepseekapikey",
    }

    def walk(value, path="$"):
        if isinstance(value, dict):
            for key, child in value.items():
                if key.lower() in forbidden_keys:
                    raise AssertionError(f"Portable payload leaks secret-bearing field {path}.{key}")
                walk(child, f"{path}.{key}")
        elif isinstance(value, list):
            for index, child in enumerate(value):
                walk(child, f"{path}[{index}]")

    walk(payload)
    for secret in (JWT_SECRET, PASSWORD):
        if secret and secret in configuration_json:
            raise AssertionError("Portable payload contains a CI authentication secret value")


def main():
    wait_ready()
    token = login()

    _, trust_before = request("GET", "/api/admin/configuration-packages/trust", token=token)
    fingerprint = trust_before["signingKeyFingerprintSha256"]
    assert len(fingerprint) == 64, trust_before
    assert trust_before["algorithm"] == "RSA-PSS-SHA256", trust_before
    assert "BEGIN PUBLIC KEY" in trust_before["publicKeyPem"], trust_before

    package_id = f"ci-p21-{int(time.time())}"
    _, package = request(
        "POST",
        "/api/admin/configuration-packages/export",
        {
            "packageId": package_id,
            "version": "ci-1",
            "siteProfile": "CI portable site package",
        },
        token,
    )
    assert package["packageId"] == package_id, package
    assert package["signature"], package
    assert len(package["configurationSha256"]) == 64, package
    assert_secret_free(package["configurationJson"])

    _, preflight = request(
        "POST",
        "/api/admin/configuration-packages/preflight",
        package,
        token,
    )
    assert preflight["accepted"] is True, preflight
    assert preflight["errors"] == [], preflight
    assert preflight["counts"] is not None, preflight

    _, stage = request(
        "POST",
        "/api/admin/configuration-packages/stage",
        package,
        token,
    )
    assert stage["staged"] is True, stage
    assert stage["packageId"] == package_id, stage

    _, staged = request("GET", "/api/admin/configuration-packages/staged", token=token)
    assert any(item["packageId"] == package_id for item in staged), staged

    tampered = dict(package)
    tampered["configurationJson"] = package["configurationJson"] + " "
    _, rejected = request(
        "POST",
        "/api/admin/configuration-packages/preflight",
        tampered,
        token,
    )
    assert rejected["accepted"] is False, rejected
    assert any("hash mismatch" in error.lower() for error in rejected["errors"]), rejected

    subprocess.run(["docker", "compose", "restart", "edge-gateway"], check=True)
    wait_ready()
    token = login()

    _, trust_after = request("GET", "/api/admin/configuration-packages/trust", token=token)
    assert trust_after["signingKeyFingerprintSha256"] == fingerprint, (trust_before, trust_after)

    _, staged_after = request("GET", "/api/admin/configuration-packages/staged", token=token)
    assert any(item["packageId"] == package_id for item in staged_after), staged_after

    print(json.dumps({
        "packageId": package_id,
        "fingerprint": fingerprint,
        "warnings": preflight["warnings"],
        "counts": preflight["counts"],
    }))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"Configuration package smoke failed: {exc}", file=sys.stderr)
        sys.exit(1)
