#!/usr/bin/env python3
"""Measure RC1 5k/20k/50k configuration + historian read capacity against a Testing host."""

from __future__ import annotations

import json
import os
import statistics
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

BASE = os.environ["CAPACITY_BASE_URL"].rstrip("/")
SECRET = os.environ["STABILITY_TEST_SECRET"]
USERNAME = os.environ.get("CAPACITY_USERNAME", "admin")
PASSWORD = os.environ.get("CAPACITY_PASSWORD", "Stability-Only-Password!42")
OUT = Path(os.environ["CAPACITY_OUTPUT"])
TIERS = (5_000, 20_000, 50_000)


def http(method: str, path: str, *, body=None, token=None, secret=False, timeout=360):
    data = None if body is None else json.dumps(body).encode()
    headers = {"Accept": "application/json"}
    if data is not None:
        headers["Content-Type"] = "application/json"
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if secret:
        headers["X-Stability-Secret"] = SECRET
    request = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            raw = response.read()
            elapsed = (time.perf_counter() - started) * 1000
            return response.status, raw, elapsed
    except urllib.error.HTTPError as exc:
        raw = exc.read()
        raise RuntimeError(f"{method} {path} -> HTTP {exc.code}: {raw[:1000]!r}") from exc


def login() -> str:
    status, raw, _ = http("POST", "/api/auth/login", body={"username": USERNAME, "password": PASSWORD}, timeout=30)
    if status != 200:
        raise RuntimeError(f"Login returned {status}")
    return json.loads(raw)["token"]


def percentile(values: list[float], q: float) -> float:
    ordered = sorted(values)
    if not ordered:
        return 0.0
    index = min(len(ordered) - 1, max(0, round((len(ordered) - 1) * q)))
    return ordered[index]


def measure_get(path: str, token: str, samples: int = 7):
    durations = []
    payload_bytes = []
    for _ in range(samples):
        status, raw, elapsed = http("GET", path, token=token, timeout=120)
        if status != 200:
            raise RuntimeError(f"GET {path} returned {status}")
        durations.append(elapsed)
        payload_bytes.append(len(raw))
    return {
        "samples": samples,
        "medianMs": round(statistics.median(durations), 2),
        "p95Ms": round(percentile(durations, 0.95), 2),
        "maxMs": round(max(durations), 2),
        "payloadBytes": max(payload_bytes),
    }


def main() -> int:
    OUT.parent.mkdir(parents=True, exist_ok=True)
    token = login()
    result = {
        "generatedAtUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "baseUrl": BASE,
        "interpretation": {
            "scope": "configuration repository, historian batch writer, authenticated tag-list API, representative historian-series read",
            "excluded": "wire-protocol acquisition throughput, 50k simultaneous live SignalR updates, target-hardware long soak",
        },
        "tiers": [],
    }

    failed = False
    for tier in TIERS:
        print(f"==> preparing {tier:,} tag tier", flush=True)
        status, raw, prepare_ms = http("POST", f"/__testing/capacity/{tier}", secret=True, timeout=600)
        if status != 200:
            raise RuntimeError(f"capacity fixture {tier} returned {status}")
        fixture = json.loads(raw)
        if fixture["persistedTagCount"] != tier:
            raise RuntimeError(f"tier {tier}: persistedTagCount={fixture['persistedTagCount']}")
        expected_rows = tier * fixture["samplesPerTag"]
        if fixture["persistedHistorianRows"] != expected_rows:
            raise RuntimeError(f"tier {tier}: historian rows {fixture['persistedHistorianRows']} != {expected_rows}")

        token = login()  # reset recreates deterministic users.
        tag_list = measure_get("/api/tags/", token, samples=3 if tier >= 50_000 else 5)
        series_tag = "capacity-000001" if tier > 1 else "stability-temperature"
        series = measure_get(f"/api/monitoring/series/{series_tag}", token, samples=10)
        status_metric = measure_get("/api/monitoring/status", token, samples=10)

        # Functional RC bounds are intentionally generous and hardware-independent.
        # They catch hangs/runaway state; timing baselines are recorded rather than
        # pretending a shared CI/Mac number is a field-appliance SLA.
        functional = {
            "exactTagCount": fixture["persistedTagCount"] == tier,
            "exactHistorianRows": fixture["persistedHistorianRows"] == expected_rows,
            "workingSetBelow2GiB": fixture["workingSetBytes"] < 2 * 1024**3,
            "tagListCompletesWithin30s": tag_list["maxMs"] < 30_000,
            "seriesP95Below5s": series["p95Ms"] < 5_000,
        }
        tier_pass = all(functional.values())
        failed = failed or not tier_pass
        result["tiers"].append({
            "tagCount": tier,
            "pass": tier_pass,
            "fixturePrepareWallMs": round(prepare_ms, 2),
            "fixture": fixture,
            "tagList": tag_list,
            "historianSeries": series,
            "monitoringStatus": status_metric,
            "functionalBounds": functional,
        })
        print(f"    {'PASS' if tier_pass else 'FAIL'}: tag list p95={tag_list['p95Ms']}ms, series p95={series['p95Ms']}ms, DB={fixture['databaseBytes']/1024/1024:.1f} MiB, WS={fixture['workingSetBytes']/1024/1024:.1f} MiB", flush=True)

    result["pass"] = not failed
    OUT.write_text(json.dumps(result, indent=2) + "\n")
    print(f"Evidence: {OUT}")
    return 1 if failed else 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        print(f"capacity qualification failed: {exc}", file=sys.stderr)
        raise SystemExit(1)
