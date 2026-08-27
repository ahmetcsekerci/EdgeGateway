#!/usr/bin/env python3
"""Real-protocol clean-install commissioning assertions for mandatory CI."""
import json
import os
import time
import urllib.error
import urllib.request

BASE = os.environ.get("EDGE_BASE", "http://127.0.0.1:8080").rstrip("/") + "/api"


def login():
    username = os.environ.get("JWT_USERNAME")
    password = os.environ.get("JWT_PASSWORD")
    if not username or not password:
        raise RuntimeError("EDGE_CI_TOKEN or JWT_USERNAME/JWT_PASSWORD must be set")

    data = json.dumps({"username": username, "password": password}).encode()
    request = urllib.request.Request(BASE + "/auth/login", data=data, method="POST")
    request.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(request, timeout=45) as response:
            payload = json.load(response)
    except urllib.error.HTTPError as error:
        raise RuntimeError(
            f"POST /auth/login: HTTP {error.code}: {error.read().decode()}"
        ) from error

    token = payload.get("token")
    if not token:
        raise RuntimeError("Authentication succeeded without returning a token")
    return token


TOKEN = os.environ.get("EDGE_CI_TOKEN") or login()


def call(method, path, body=None):
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(BASE + path, data=data, method=method)
    request.add_header("Content-Type", "application/json")
    request.add_header("Authorization", f"Bearer {TOKEN}")
    try:
        with urllib.request.urlopen(request, timeout=45) as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        raise RuntimeError(f"{method} {path}: HTTP {error.code}: {error.read().decode()}") from error


connections = [
    {"id": "ci-opc-dynamic", "name": "CI OPC", "protocol": "OpcUa", "host": "plant-simulator", "port": 50000, "slaveId": 1, "pollingIntervalMs": 500, "enabled": True, "securityPolicy": "None", "authMode": "Anonymous", "topicFilter": ""},
    {"id": "ci-modbus-dynamic", "name": "CI Modbus", "protocol": "ModbusTcp", "host": "plant-simulator", "port": 5020, "slaveId": 1, "pollingIntervalMs": 500, "enabled": True, "securityPolicy": "None", "authMode": "Anonymous", "topicFilter": ""},
    {"id": "ci-mqtt-dynamic", "name": "CI MQTT", "protocol": "Mqtt", "host": "mosquitto", "port": 1883, "slaveId": 1, "pollingIntervalMs": 500, "enabled": True, "securityPolicy": "None", "authMode": "Anonymous", "topicFilter": "#"},
]

for connection in connections:
    call("POST", "/adapters", connection)

for connection in connections:
    result = call("POST", "/tags/discover", {"adapterInstanceId": connection["id"]})
    tags = result.get("tags", [])
    if not tags:
        raise RuntimeError(f"{connection['id']} produced no real discovered tags: {result.get('progress')}")
    selected = [tag for tag in tags if tag.get("dataType", "").lower() in
                {"float", "double", "int16", "uint16", "int32", "uint32", "int64", "uint64", "bool", "boolean", "string"}][:3]
    if not selected:
        raise RuntimeError(f"{connection['id']} discovered no canonically supported values")
    if any(tag.get("adapterInstance") != connection["id"] for tag in selected):
        raise RuntimeError(f"{connection['id']} discovery lost Connection identity")
    imported = call("POST", "/tags/discover/import", {"adapterInstanceId": connection["id"], "tags": selected})
    if imported.get("imported", 0) < 1:
        raise RuntimeError(f"{connection['id']} canonical import did not apply: {imported}")

deadline = time.time() + 90
pending = {connection["id"] for connection in connections}
while pending and time.time() < deadline:
    for connection_id in list(pending):
        report = call("GET", f"/adapters/{connection_id}/commissioning")
        if report.get("ready") and report.get("freshTagCount", 0) > 0:
            pending.remove(connection_id)
    time.sleep(2)
if pending:
    raise RuntimeError(f"No fresh Good telemetry for commissioned Connections: {sorted(pending)}")

tags = call("GET", "/tags/")
for connection in connections:
    if not any(tag.get("adapterInstance") == connection["id"] for tag in tags):
        raise RuntimeError(f"Persisted tags missing exact binding for {connection['id']}")
print("Real discovery/import/telemetry commissioning passed for OPC UA, Modbus TCP, and MQTT.")
