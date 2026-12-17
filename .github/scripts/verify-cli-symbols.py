"""Verify that the packed CLI symbols use portable paths."""

from pathlib import Path
import sys
from zipfile import ZipFile


package = Path(sys.argv[1])
task = "GhaylStack.CLI"
markers = (
    "\\users\\", "/users/", "/home/runner/", "\\a\\_temp\\",
    "/runner/_work/", ".codex",
)
with ZipFile(package) as archive:
    for extension in (".dll", ".pdb"):
        name, = (path for path in archive.namelist() if path.endswith(f"/{task}{extension}"))
        content = archive.read(name).lower()
        if any(marker.encode(encoding) in content for marker in markers for encoding in ("utf-8", "utf-16le")):
            raise SystemExit(f"{task}{extension} contains a local build path")
print("CLI binary and symbols passed build path validation.")
