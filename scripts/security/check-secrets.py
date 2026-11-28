#!/usr/bin/env python3
"""Check tracked source and optional Git history without printing secret values."""

from __future__ import annotations

import argparse
import math
import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

PATTERNS = {
    "provider key": re.compile(
        r"\b(?:sk-(?:proj-|ant-api\d+-)?[A-Za-z0-9_-]{20,}|"
        r"AIza[A-Za-z0-9_-]{30,}|gh[pousr]_[A-Za-z0-9]{30,}|"
        r"github_pat_[A-Za-z0-9_]{40,}|(?:AKIA|ASIA)[A-Z0-9]{16}|"
        r"xox[baprs]-[A-Za-z0-9-]{15,}|SG\.[\w-]{20,}\.[\w-]{20,}|npm_[A-Za-z0-9]{30,})"
    ),
    "private key": re.compile(r"-----BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-----"),
    "bearer JWT": re.compile(r"\beyJ[A-Za-z0-9_-]{12,}\.eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{16,}"),
    "credential URL": re.compile(r"\b(?:https?|postgres(?:ql)?|mysql|mongodb(?:\+srv)?|redis|amqps?)://[^\s/<>\"':@]+:[^\s/<>\"'@]+@[^\s/<>\"']+"),
}
ASSIGNMENT = re.compile(
    r"""(?ix)["']?(?:api[_-]?key|client[_-]?secret|jwt[_:.]?secret|"""
    r"""access[_-]?token|auth[_-]?token|sharedaccesskey|password|passwd|pwd|secret)"""
    r"""["']?\s*[:=]\s*(["'])([^\r\n"']{12,256})\1"""
)
PLACEHOLDERS = ("$" + "{", "$(", "<", "YOUR_", "REPLACE_", "***", "REDACTED")
FIXTURE_MARKERS = (
    "not-for-production", "unit-test", "testing-signing", "ci-only",
    "test-secret", "defaultsecret-changeme",
)
DEMO_PASSWORD = "EdgeGatewayDemo!2026"


def entropy(value: str) -> float:
    counts = Counter(value)
    return -sum((n / len(value)) * math.log2(n / len(value)) for n in counts.values())


def scan_text(path: str, content: str) -> list[tuple[int, str]]:
    findings: list[tuple[int, str]] = []
    for kind, pattern in PATTERNS.items():
        for match in pattern.finditer(content):
            if kind == "credential URL":
                host = match.group(0).split("@", 1)[1].split(":", 1)[0].lower()
                if host.endswith((".example", ".invalid")) or host == "example.com":
                    continue
            findings.append((content.count("\n", 0, match.start()) + 1, kind))

    # Only generic fixture literals are exempt. Recognized keys remain checked.
    if path.startswith(("tests/", "frontend/e2e/", "src/EdgeGateway.Host/Testing/")):
        return findings
    for match in ASSIGNMENT.finditer(content):
        value = match.group(2)
        if value == DEMO_PASSWORD or value.startswith(PLACEHOLDERS):
            continue
        if any(marker in value.lower() for marker in FIXTURE_MARKERS):
            continue
        if entropy(value) >= 3.5:
            findings.append((content.count("\n", 0, match.start()) + 1, "suspicious credential literal"))
    return findings


def sensitive_path(path: str) -> bool:
    name = Path(path).name.lower()
    return (
        (name.startswith(".env") and name != ".env.example")
        or name.startswith(("id_rsa", "id_ed25519"))
        or name.endswith((".key", ".pfx", ".p12", ".jks", ".keystore"))
        or (path.startswith("cloudflared/") and name.startswith("credentials") and name.endswith(".json"))
    )


def git(root: Path, *args: str) -> bytes:
    return subprocess.check_output(["git", "-C", str(root), *args], stderr=subprocess.PIPE)


def scan_repository(root: Path, history: bool = False) -> tuple[list[str], int]:
    findings: list[str] = []
    paths = git(root, "ls-files", "-z").decode("utf-8").split("\0")
    scanned = 0
    for path in filter(None, paths):
        if sensitive_path(path):
            findings.append(f"{path}: sensitive file tracked by Git")
        file = root / path
        if file.is_file():
            scanned += 1
            for line, kind in scan_text(path, file.read_bytes().decode("utf-8", errors="ignore")):
                findings.append(f"{path}:{line}: {kind} (value withheld)")
    if history:
        objects = git(root, "rev-list", "--objects", "--all").decode("utf-8").splitlines()
        process = subprocess.Popen(
            ["git", "-C", str(root), "cat-file", "--batch"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE,
        )
        assert process.stdin is not None and process.stdout is not None
        try:
            for row in objects:
                sha, _, path = row.partition(" ")
                process.stdin.write((sha + "\n").encode())
                process.stdin.flush()
                header = process.stdout.readline().decode().split()
                if len(header) != 3:
                    raise RuntimeError("Git returned an unexpected object header")
                size = int(header[2])
                data = process.stdout.read(size)
                process.stdout.read(1)
                if header[1] not in ("blob", "commit"):
                    continue
                if header[1] == "blob" and sensitive_path(path):
                    findings.append(f"{sha[:12]}:{path}: sensitive file in history")
                for line, kind in scan_text(path, data.decode("utf-8", errors="ignore")):
                    findings.append(f"{sha[:12]}:{path or 'commit message'}:{line}: {kind} (value withheld)")
        finally:
            process.stdin.close()
            process.stdout.close()
            if process.wait() != 0:
                raise RuntimeError("Git object reader failed")
    return sorted(set(findings)), scanned


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--history", action="store_true", help="Also check every locally reachable Git object")
    args = parser.parse_args()
    try:
        findings, count = scan_repository(args.root.resolve(), args.history)
    except (OSError, RuntimeError, subprocess.CalledProcessError) as exc:
        print(f"Secret check could not complete: {type(exc).__name__}", file=sys.stderr)
        return 2
    if findings:
        for finding in findings:
            print(f"ERROR: {finding}", file=sys.stderr)
        return 1
    print(f"Secret check passed for {count} tracked files" + (" and locally reachable history." if args.history else "."))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
