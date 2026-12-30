"""Refresh the package allowlist from the Git index or check it in CI."""
from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
if subprocess.check_output(["git", "ls-files", "--unmerged", "-z"], cwd=root):
    sys.exit("Resolve unmerged index entries before generating the template inventory.")
names = subprocess.check_output(["git", "ls-files", "-z"], cwd=root).decode().split("\0")
skip = (
    "src/Host/GhaylStack.Migrations.PostgreSQL/",
    ".github/", ".devcontainer/", "templates/", "branding/", "src/Tools/", ".vscode/",
    "tools/independence/", "tools/compatibility/", "docs/independence/", "docs/architecture/adr/",
)
# Keep maintainer-facing documentation out of distributed projects; include
# the operational limitations and deployment guides generated users need.
docs = {"README.md", "README.ar.md", "SECURITY.md", "CHANGELOG.md", "DEVELOPMENT.md", "docs/TEST-EVIDENCE.md"}
docs.update({
    "GHAYL-PROVENANCE-AUDIT.md",
    "GHAYL-FUNCTIONAL-BASELINE.md",
    "GHAYLSTACK-INDEPENDENCE-CERTIFICATION.md",
    "docs/ar/ghaylstack-2-developer.md",
    "docs/en/ghaylstack-2-developer.md",
})
content = "".join(p + "\n" for p in sorted(names) if p and not p.startswith(skip) and p not in docs and not p.startswith("RELEASE-NOTES-"))
manifest = root / "templates/content-files.txt"
if "--check" in sys.argv:
    if manifest.read_text(encoding="utf8") != content:
        sys.exit("Refresh templates/content-files.txt with python templates/manifest.py")
else:
    manifest.write_text(content, encoding="utf8", newline="\n")
