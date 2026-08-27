#!/usr/bin/env python3
"""Non-destructive EdgeGateway RC endurance monitor for an already-running stack."""

from __future__ import annotations

import argparse
import json
import os
import statistics
import time
import urllib.error
import urllib.request
from pathlib import Path


def request(base: str, method: str, path: str, token: str | None = None, body=None, timeout=15):
    data = None if body is None else json.dumps(body).encode()
    headers = {"Accept": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if data is not None:
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(base + path, data=data, method=method, headers=headers)
    started = time.perf_counter()
    with urllib.request.urlopen(req, timeout=timeout) as response:
        raw = response.read()
        return response.status, raw, round((time.perf_counter() - started) * 1000, 2)


def login(base: str, username: str, password: str) -> str:
    _, raw, _ = request(base, "POST", "/api/auth/login", body={"username": username, "password": password})
    return json.loads(raw)["token"]


def classify(hours: float) -> str:
    if hours >= 72:
        return "FINAL-72H"
    if hours >= 24:
        return "EXTENDED-24H"
    return "SHAKEDOWN"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--hours", type=float, default=2.0)
    parser.add_argument("--duration-seconds", type=float, default=None,
                        help="Test-only/short qualification duration; classification still uses --hours.")
    parser.add_argument("--interval", type=float, default=60.0)
    parser.add_argument("--base-url", default=os.environ.get("SOAK_BASE_URL", "http://127.0.0.1:8080"))
    parser.add_argument("--output-dir", default=None,
                        help="Evidence directory. Defaults to the timestamped local soak directory.")
    parser.add_argument("--latest-path", default="docs/operations/qualification/local/latest-soak.md",
                        help="Operator-readable latest-result path.")
    parser.add_argument("--max-consecutive-failures", type=int, default=2)
    parser.add_argument("--min-success-ratio", type=float, default=0.99)
    args = parser.parse_args()
    if (args.hours <= 0 or args.interval < 1 or args.max_consecutive_failures < 0
            or not 0 < args.min_success_ratio <= 1):
        parser.error("hours must be >0, interval must be >=1 second, and failure bound must be >=0")
    if args.duration_seconds is not None and args.duration_seconds <= 0:
        parser.error("duration-seconds must be >0")

    username = os.environ.get("SOAK_USERNAME") or os.environ.get("JWT_USERNAME")
    password = os.environ.get("SOAK_PASSWORD") or os.environ.get("JWT_PASSWORD")
    if not username or not password:
        raise SystemExit("SOAK_USERNAME/SOAK_PASSWORD (or JWT_USERNAME/JWT_PASSWORD) are required")

    base = args.base_url.rstrip("/")
    stamp = time.strftime("%Y%m%dT%H%M%SZ", time.gmtime())
    out_dir = Path(args.output_dir) if args.output_dir else Path("docs/operations/qualification/local/soak") / stamp
    out_dir.mkdir(parents=True, exist_ok=True)
    raw_path = out_dir / "samples.ndjson"
    summary_path = out_dir / "summary.json"
    latest_path = Path(args.latest_path)

    token = login(base, username, password)
    duration_seconds = args.duration_seconds if args.duration_seconds is not None else args.hours * 3600
    deadline = time.monotonic() + duration_seconds
    samples = []
    auth_refreshes = 0
    request_failures = 0
    consecutive_failures = 0
    max_consecutive_failures = 0

    with raw_path.open("w") as raw_file:
        while time.monotonic() < deadline:
            iteration_started = time.monotonic()
            sample = {"atUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())}
            try:
                live_status, _, live_ms = request(base, "GET", "/health/live")
                sample["livenessStatus"] = live_status
                sample["livenessMs"] = live_ms

                ready_status, ready_raw, ready_ms = request(base, "GET", "/health/ready")
                readiness = json.loads(ready_raw)
                sample["readinessStatus"] = ready_status
                sample["readinessMs"] = ready_ms
                sample["readiness"] = readiness

                try:
                    diag_status, diag_raw, diag_ms = request(base, "GET", "/api/diagnostics", token=token)
                except urllib.error.HTTPError as exc:
                    if exc.code != 401:
                        raise
                    token = login(base, username, password)
                    auth_refreshes += 1
                    diag_status, diag_raw, diag_ms = request(base, "GET", "/api/diagnostics", token=token)
                sample["diagnosticsStatus"] = diag_status
                sample["diagnosticsMs"] = diag_ms
                sample["diagnostics"] = json.loads(diag_raw)

                snapshot_status, snapshot_raw, snapshot_ms = request(base, "GET", "/api/monitoring/snapshots", token=token)
                snapshots = json.loads(snapshot_raw)
                sample["snapshotsStatus"] = snapshot_status
                sample["snapshotsMs"] = snapshot_ms
                sample["snapshotCount"] = len(snapshots)
                sample["goodSnapshotCount"] = sum(1 for item in snapshots if str(item.get("quality", "")).lower() in ("0", "good"))
                consecutive_failures = 0
            except Exception as exc:
                request_failures += 1
                consecutive_failures += 1
                max_consecutive_failures = max(max_consecutive_failures, consecutive_failures)
                sample["error"] = f"{type(exc).__name__}: {exc}"

            samples.append(sample)
            raw_file.write(json.dumps(sample, separators=(",", ":")) + "\n")
            raw_file.flush()

            delay = args.interval - (time.monotonic() - iteration_started)
            if delay > 0 and time.monotonic() < deadline:
                time.sleep(delay)

    diagnostics = [s["diagnostics"] for s in samples if "diagnostics" in s]
    if not diagnostics:
        raise SystemExit("No successful diagnostics samples were collected")

    def values(path):
        result = []
        for item in diagnostics:
            current = item
            try:
                for key in path:
                    current = current[key]
                result.append(float(current))
            except (KeyError, TypeError, ValueError):
                pass
        return result

    working_sets = values(("process", "workingSetBytes"))
    managed = values(("process", "managedMemoryBytes"))
    threads = values(("process", "threadCount"))
    queues = values(("queue", "utilizationPercent"))
    sensor_rows = values(("database", "sensorDataRows"))
    processed = values(("queue", "totalProcessed"))
    db_bytes = values(("database", "totalFileBytes"))
    database_queries_healthy = [
        bool(item.get("database", {}).get("countQueryHealthy")) for item in diagnostics
    ]
    readiness_samples = [s["readiness"] for s in samples if "readiness" in s]
    disk_usage = []
    for readiness in readiness_samples:
        for check in readiness.get("checks", []):
            if str(check.get("name", "")).lower() == "disk":
                try:
                    disk_usage.append(float(check.get("metadata", {}).get("usagePercent")))
                except (TypeError, ValueError):
                    pass

    successful_ratio = (len(samples) - request_failures) / max(1, len(samples))
    telemetry_progressed = (processed[-1] > processed[0]) if len(processed) >= 2 else False
    historian_progressed = (sensor_rows[-1] > sensor_rows[0]) if len(sensor_rows) >= 2 else False
    working_set_growth = ((working_sets[-1] - working_sets[0]) / max(1, working_sets[0])) if len(working_sets) >= 2 else 0.0

    functional = {
        "sampleSuccessWithinBound": successful_ratio >= args.min_success_ratio,
        "maxConsecutiveFailuresWithinBound": max_consecutive_failures <= args.max_consecutive_failures,
        "databaseCountQueriesHealthy": bool(database_queries_healthy) and all(database_queries_healthy),
        "readinessAlwaysHealthy": bool(readiness_samples),
        "workingSetBelow2GiB": max(working_sets, default=0) < 2 * 1024**3,
        "threadCountBelow500": max(threads, default=0) < 500,
        "queueUtilizationBelow90Percent": max(queues, default=0) < 90,
        "telemetryProcessedProgressed": telemetry_progressed,
        "historianRowsProgressed": historian_progressed,
    }
    passed = all(functional.values())
    tier = classify(args.hours)

    summary = {
        "generatedAtUtc": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "requestedHours": args.hours,
        "intervalSeconds": args.interval,
        "classification": tier,
        "pass": passed,
        "sampleCount": len(samples),
        "sampleSuccessRatio": successful_ratio,
        "minimumSampleSuccessRatio": args.min_success_ratio,
        "requestFailures": request_failures,
        "maxConsecutiveFailures": max_consecutive_failures,
        "authRefreshes": auth_refreshes,
        "functionalBounds": functional,
        "process": {
            "workingSetFirstBytes": working_sets[0] if working_sets else None,
            "workingSetLastBytes": working_sets[-1] if working_sets else None,
            "workingSetMaxBytes": max(working_sets, default=0),
            "workingSetGrowthRatio": working_set_growth,
            "managedMemoryMaxBytes": max(managed, default=0),
            "threadCountMax": max(threads, default=0),
        },
        "queue": {
            "utilizationMaxPercent": max(queues, default=0),
            "totalProcessedFirst": processed[0] if processed else None,
            "totalProcessedLast": processed[-1] if processed else None,
        },
        "database": {
            "sensorRowsFirst": sensor_rows[0] if sensor_rows else None,
            "sensorRowsLast": sensor_rows[-1] if sensor_rows else None,
            "fileBytesFirst": db_bytes[0] if db_bytes else None,
            "fileBytesLast": db_bytes[-1] if db_bytes else None,
            "diskUsageMaxPercent": max(disk_usage, default=None),
            "countQueriesAlwaysHealthy": bool(database_queries_healthy) and all(database_queries_healthy),
        },
        "latency": {
            "diagnosticsMedianMs": statistics.median([s["diagnosticsMs"] for s in samples if "diagnosticsMs" in s]),
            "snapshotsMedianMs": statistics.median([s["snapshotsMs"] for s in samples if "snapshotsMs" in s]),
            "readinessMedianMs": statistics.median([s["readinessMs"] for s in samples if "readinessMs" in s]),
        },
    }
    summary_path.write_text(json.dumps(summary, indent=2) + "\n")

    latest_path.parent.mkdir(parents=True, exist_ok=True)
    final_word = "PASS" if passed else "FAIL"
    qualification_note = (
        "This run qualifies the RC endurance gate." if tier == "FINAL-72H"
        else "This is a pre-final endurance shakedown; a >=72h run is still required for final RC endurance evidence."
    )
    latest_path.write_text(
        "# EdgeGateway RC1 soak qualification\n\n"
        f"- Result: **{final_word}**\n"
        f"- Classification: **{tier}**\n"
        f"- Requested duration: {args.hours:g} hours\n"
        f"- Samples: {len(samples)}\n"
        f"- Successful sample ratio: {successful_ratio:.3%}\n"
        f"- Max working set: {max(working_sets, default=0)/1024/1024:.1f} MiB\n"
        f"- Working-set growth: {working_set_growth:.1%}\n"
        f"- Max queue utilization: {max(queues, default=0):.1f}%\n"
        f"- Telemetry processed progressed: {telemetry_progressed}\n"
        f"- Historian rows progressed: {historian_progressed}\n\n"
        f"{qualification_note}\n\n"
        f"Raw evidence: `docs/operations/qualification/local/soak/{stamp}/summary.json`\n"
    )
    print(latest_path.read_text())
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
