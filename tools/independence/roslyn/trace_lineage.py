"""Trace candidate C# files through an ancestor to an external reference."""

import argparse
import json
from collections import Counter, defaultdict
from pathlib import Path

from rank_history import commit, git, normalized_text, tree


def sources(repo, sha):
    return {p.decode(): oid for p, oid in tree(repo, sha).items() if p.lower().endswith(b".cs")}


def changes(repo, ancestor, sha):
    git(repo, "merge-base", "--is-ancestor", ancestor, sha)
    data = git(repo, "diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%",
               "--name-status", "-z", ancestor, sha, "--", ":(top,icase)*.cs")
    records = iter(data.decode().rstrip("\x00").split("\x00"))
    for status in records:
        if not status:
            break
        old = next(records)
        new = next(records) if status.startswith("R") else old
        if status != "D":
            yield new, (status, None if status == "A" else old)


def trace(args):
    candidate = commit(args.local, args.revision)
    anchor = commit(args.local, args.anchor)
    upstream = commit(args.reference, args.ref)
    source, initial = sources(args.local, candidate), sources(args.local, anchor)
    previous = dict(changes(args.local, anchor, candidate))
    external = sources(args.reference, upstream)
    local_keys = normalized_text(args.local, args.local_alias)(set(source.values()) | set(initial.values()))
    ref_keys = normalized_text(args.reference, args.reference_alias)(set(external.values()))
    locations = defaultdict(list)
    for path, oid in external.items():
        locations[ref_keys[oid]].append({"path": path, "blob": oid.decode()})

    for path, oid in source.items():
        relation, old = previous.get(path, ("=", path))
        before = initial[old] if old is not None else None
        if relation == "=" and before != oid:
            raise RuntimeError("Inconsistent Git difference for " + path)
        now_matches = locations.get(local_keys[oid], [])
        prior_matches = locations.get(local_keys[before], []) if before is not None else []
        yield {
            "commit": candidate, "path": path, "blob": oid.decode(),
            "anchor": anchor, "anchorPath": old, "anchorBlob": before.decode() if before else None,
            "gitChange": relation, "reference": upstream,
            "normalizedMatches": now_matches, "anchorNormalizedMatches": prior_matches,
        }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("local", type=Path)
    parser.add_argument("revision")
    parser.add_argument("anchor")
    parser.add_argument("reference", type=Path)
    parser.add_argument("ref")
    parser.add_argument("output", type=Path)
    parser.add_argument("--local-alias", action="append", required=True)
    parser.add_argument("--reference-alias", action="append", required=True)
    args = parser.parse_args()
    counts = Counter()
    with args.output.open("x", encoding="utf-8") as out:
        for item in trace(args):
            out.write(json.dumps(item) + "\n")
            current = bool(item["normalizedMatches"])
            previous = bool(item["anchorNormalizedMatches"])
            counts[(item["gitChange"][0], current, previous)] += 1
    print("(Git change, match now, match at anchor):", counts)
