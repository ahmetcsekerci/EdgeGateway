import json
import os
import subprocess
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


class FakeGateway(BaseHTTPRequestHandler):
    counter = 0

    def log_message(self, *_args):
        pass

    def _json(self, payload):
        raw = json.dumps(payload).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_POST(self):
        self._json({"token": "qualification-token"})

    def do_GET(self):
        type(self).counter += 1
        n = type(self).counter
        if self.path == "/health/live":
            self._json({"status": "Alive"})
        elif self.path == "/health/ready":
            self._json({"status": "Healthy", "checks": [{"name": "disk", "status": "Healthy", "metadata": {"usagePercent": 42.0}}]})
        elif self.path == "/api/diagnostics":
            self._json({
                "process": {"workingSetBytes": 100_000_000 + n, "managedMemoryBytes": 20_000_000, "threadCount": 20},
                "queue": {"utilizationPercent": 1, "totalProcessed": n},
                "database": {"sensorDataRows": n, "totalFileBytes": 4096, "countQueryHealthy": True},
            })
        elif self.path == "/api/monitoring/snapshots":
            self._json([{"quality": "Good"}])
        else:
            self.send_error(404)


class SoakMonitorTests(unittest.TestCase):
    def test_short_run_emits_passing_machine_readable_evidence(self):
        server = ThreadingHTTPServer(("127.0.0.1", 0), FakeGateway)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            with tempfile.TemporaryDirectory() as directory:
                result = subprocess.run(
                    [
                        "python3", "scripts/qualification/soak-monitor.py",
                        "--hours", "0.001", "--duration-seconds", "2.2",
                        "--interval", "1", "--base-url", f"http://127.0.0.1:{server.server_port}",
                        "--output-dir", directory, "--latest-path", str(Path(directory) / "latest.md"),
                    ],
                    cwd=ROOT,
                    env={**os.environ, "SOAK_USERNAME": "test", "SOAK_PASSWORD": "test"},
                    text=True,
                    capture_output=True,
                    check=False,
                )
                self.assertEqual(0, result.returncode, result.stderr + result.stdout)
                summary = json.loads((Path(directory) / "summary.json").read_text())
                self.assertTrue(summary["pass"])
                self.assertGreaterEqual(summary["sampleCount"], 2)
                self.assertEqual(42.0, summary["database"]["diskUsageMaxPercent"])
                self.assertTrue(summary["database"]["countQueriesAlwaysHealthy"])
        finally:
            server.shutdown()
            server.server_close()


if __name__ == "__main__":
    unittest.main()
