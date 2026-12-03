"""Check all GitHub ZIP members against the exact checked-out Git tree."""
import hashlib
from pathlib import Path
import subprocess
import sys
import zipfile

archive = Path(sys.argv[1])
expected = {}
for record in subprocess.check_output(["git", "ls-tree", "-rz", "HEAD"]).split(b"\0")[:-1]:
    meta, path = record.split(b"\t", 1)
    mode, kind, digest = meta.split()
    if kind != b"blob" or mode not in (b"100644", b"100755"):
        raise ValueError("Unexpected non-file entry")
    expected[path.decode()] = digest.decode()

with zipfile.ZipFile(archive) as bundle:
    roots = set()
    converted = 0
    for item in bundle.infolist():
        root, _, path = item.filename.partition("/")
        roots.add(root)
        if item.is_dir():
            continue
        data = bundle.read(item)
        header = f"blob {len(data)}\0".encode()
        digest = expected.pop(path)
        if hashlib.sha1(header + data, usedforsecurity=False).hexdigest() != digest:
            # Git archives can apply the repository's checkout line endings.
            # Require the exact original blob after Git's path-specific conversion.
            canonical = subprocess.check_output(
                ["git", "hash-object", "--path=" + path, "--stdin"], input=data
            ).decode().strip()
            if canonical != digest:
                raise ValueError(f"Content mismatch in {path}")
            converted += 1
    if expected or len(roots) != 1:
        raise ValueError("Incomplete source archive")
print(f"Files requiring Git checkout conversion = {converted}")
print(f"Verified all Git blobs. GitHub ZIP bytes = {archive.stat().st_size}")
print(f"SHA256 = {hashlib.sha256(archive.read_bytes()).hexdigest()}")
