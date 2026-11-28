#!/usr/bin/env python3
"""Validate local Markdown links without fetching external URLs."""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path
from urllib.parse import unquote, urlsplit

LINK = re.compile(r"!?\[[^\]]*\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
EXCLUDED = {".git", "node_modules", "bin", "obj", "wwwroot", ".local-data"}


def validate_links(root: Path) -> list[str]:
    errors: list[str] = []
    for path in root.rglob("*.md"):
        if any(part in EXCLUDED for part in path.relative_to(root).parts):
            continue
        content = path.read_text(encoding="utf-8")
        fence = re.escape(chr(96) * 3)
        content = re.sub(fence + r".*?" + fence, "", content, flags=re.DOTALL)
        for match in LINK.finditer(content):
            target = urlsplit(match.group(1).strip("<>"))
            if target.scheme or target.netloc or not target.path:
                continue
            candidate = (root / unquote(target.path).lstrip("/")) if target.path.startswith("/") else (path.parent / unquote(target.path))
            candidate = candidate.resolve()
            if not candidate.is_relative_to(root.resolve()):
                errors.append(f"{path.relative_to(root)}: link leaves repository: {target.path}")
            elif not candidate.exists():
                errors.append(f"{path.relative_to(root)}: missing link target: {target.path}")
    return sorted(set(errors))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    args = parser.parse_args()
    errors = validate_links(args.root.resolve())
    if errors:
        for error in errors:
            print(f"ERROR: {error}", file=sys.stderr)
        return 1
    print("Documentation links passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
