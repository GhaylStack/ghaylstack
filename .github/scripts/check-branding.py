#!/usr/bin/env python3
"""Guard public GhaylStack guides against legacy branding and stale links."""
from pathlib import Path
import re
import sys

root = Path(__file__).resolve().parents[2]
public_docs = [
    root / "README.md",
    root / "README.ar.md",
    root / "README-template.md",
    root / "START-HERE.md",
    root / "KNOWN-LIMITATIONS.md",
    root / "deploy/docker/README.md",
    root / "docs/DEPLOY-HTTPS.md",
    root / "docs/WINDOWS-LOCAL.md",
    root / "clients/admin/README.md",
    root / "clients/dashboard/README.md",
    root / "src/Host/GhaylStack.DbMigrator/README.md",
]
bad = re.compile(r"(?i)\\b(?:FullStackHero|AsasStack|FSH|fsh-admin|fsh-dashboard|fsh-signalr)\\b|FSH_")
errors = []
for path in public_docs:
    if not path.is_file():
        errors.append(f"missing guide: {path.relative_to(root)}")
        continue
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        if bad.search(line):
            errors.append(f"{path.relative_to(root)}:{number}: legacy brand identifier")
if errors:
    print("\n".join(errors), file=sys.stderr)
    raise SystemExit(1)
print(f"Public GhaylStack guide branding verified ({len(public_docs)} files).")
