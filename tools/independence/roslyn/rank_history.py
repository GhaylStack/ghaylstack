"""Rank potential upstream snapshots by Git blobs and alias-normalized C# text.

This is a discovery tool. A close match is not a historical parent certificate.
The scan never checks out, compiles or executes an upstream file.
"""

import argparse
import csv
import hashlib
import io
import re
import subprocess
from pathlib import Path


def git(repo, *args, payload=None):
    return subprocess.run(
        ["git", "--no-lazy-fetch", "--no-replace-objects", "-C", str(repo), *args],
        input=payload, check=True, stdout=subprocess.PIPE
    ).stdout


def commit(repo, ref):
    return git(repo, "rev-parse", "--verify", "--end-of-options", ref + "^{commit}").decode().strip()


def tree(repo, sha):
    records = git(repo, "ls-tree", "--full-tree", "-r", "-z", sha).split(b"\0")
    blobs = {}
    for record in records:
        if record:
            info, name = record.split(b"\t", 1)
            mode, kind, oid = info.split()
            if kind == b"blob" and mode.startswith(b"100"):
                blobs[name] = oid
    return blobs


def read_blobs(repo, oids):
    ids = sorted(oids)
    if not ids:
        return
    data = io.BytesIO(git(repo, "cat-file", "--batch", payload=b"\n".join(ids) + b"\n"))
    for expected in ids:
        oid, kind, length = data.readline().split()
        if kind != b"blob" or oid != expected:
            raise ValueError("Unexpected object in cat-file output")
        content = data.read(int(length))
        if data.read(1) != b"\n":
            raise ValueError("Truncated cat-file output")
        yield oid, content


def normalized_text(repo, aliases):
    # Deliberately literal, case-sensitive replacement. Do not suppress lines
    # of code, comments or whitespace beyond BOM and CRLF normalization.
    if not aliases or not all(aliases):
        raise ValueError("Specify a non-empty literal alias")
    match = re.compile(b"|".join(re.escape(s.encode()) for s in sorted(aliases, key=len, reverse=True)))
    cache = {}

    def fingerprint(oids):
        missing = sorted(oids - cache.keys())
        for oid, text in read_blobs(repo, missing):
            text = text.removeprefix(b"\xef\xbb\xbf").replace(b"\r\n", b"\n")
            cache[oid] = hashlib.sha256(match.sub(b"<alias>", text)).digest()
        return {oid: cache[oid] for oid in oids}

    return fingerprint


def groups(files):
    return (
        set(files.values()),
        {oid for name, oid in files.items() if name.lower().endswith(b".cs")},
        {oid for name, oid in files.items() if name.lower().endswith((b".tsx", b".ts", b".jsx", b".js"))},
    )


def rank(args):
    org = commit(args.local, args.revision)
    base = commit(args.reference, args.start)
    head = commit(args.reference, args.end)
    history = git(args.reference, "rev-list", "--first-parent", head).decode().splitlines()
    if base not in history:
        raise ValueError("Start must appear in the first-parent history of end")
    target, cs, web = groups(tree(args.local, org))
    wanted = set(normalized_text(args.local, args.local_alias)(cs).values())
    normalize = normalized_text(args.reference, args.reference_alias)
    for rev in history[:history.index(base) + 1]:
        blobs, code, js = groups(tree(args.reference, rev))
        normalized = set(normalize(code).values())
        yield {
            "local": org, "reference": rev,
            "common_blobs": len(target & blobs),
            "common_csharp": len(cs & code),
            "common_js_ts": len(web & js),
            "common_csharp_normalized": len(wanted & normalized),
            "local_csharp_normalized": len(wanted),
            "reference_csharp_normalized": len(normalized),
        }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("local", type=Path)
    parser.add_argument("revision")
    parser.add_argument("reference", type=Path)
    parser.add_argument("start")
    parser.add_argument("end")
    parser.add_argument("output", type=Path)
    parser.add_argument("--local-alias", action="append", required=True)
    parser.add_argument("--reference-alias", action="append", required=True)
    options = parser.parse_args()
    rows = list(rank(options))
    with options.output.open("x", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=rows[0].keys())
        writer.writeheader()
        writer.writerows(rows)
    print("Snapshots:", len(rows))
    print("Most normalized C# overlap:", max(rows, key=lambda r: r["common_csharp_normalized"]))
