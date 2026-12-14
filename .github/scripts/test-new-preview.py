"""Exercise the built CLI without installing the template or writing a project."""
import os
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory

repo = Path(__file__).resolve().parents[2]
cli = repo / "src/Tools/CLI/bin/Release/net11.0/GhaylStack.CLI.dll"
if not cli.is_file():
    raise SystemExit("Build src/Tools/CLI in Release mode first.")


def preview(root, *args, ok=True):
    result = subprocess.run(
        ["dotnet", str(cli), "new", "Canal", "--non-interactive", "--dry-run", *args],
        cwd=root, capture_output=True, text=True, encoding="utf-8", timeout=30,
        env={**os.environ, "NO_COLOR": "1", "GHAYL_NO_UPDATE_CHECK": "1"},
    )
    text = " ".join(re.sub(r"\x1b\[[\d;]*m", "", result.stdout + result.stderr).split())
    assert (result.returncode == 0) == ok, text
    return text


with TemporaryDirectory() as directory:
    root = Path(directory)
    default = preview(root)
    for phrase in ("Aspire: yes", "Frontend: yes", "Mobile: no", "Web npm: npm ci", "Git init: yes"):
        assert phrase in default, default
    mobile = preview(root, "--no-frontend", "--no-aspire", "--mobile", "-o", "test [A]")
    for phrase in ("Frontend: no", "Aspire: no", "Mobile: yes", "Web npm: skip", "test [A]"):
        assert phrase in mobile, mobile
    assert "Web npm: skip" in preview(root, "--skip-install")
    assert not list(root.iterdir()), "Preview must leave the parent empty"
    dest = root / "Canal"
    dest.mkdir()
    preview(root)
    assert not list(dest.iterdir())
    item = dest / "keep.txt"
    item.write_text("unchanged", encoding="utf-8")
    assert "not empty" in preview(root, ok=False)
    assert "file already exists" in preview(root, "-o", str(item), ok=False)
    assert item.read_text(encoding="utf-8") == "unchanged"
    assert list(dest.iterdir()) == [item]
print("Project preview variants and destination checks passed.")
