"""Reconcile a completed scanner run with an independently supplied Git manifest.

This checks that the claimed inputs and recorded references correspond. It
does not verify authorship, guarantee semantic resolution or approve a release.
"""

import argparse
import hashlib
import json
import re
from collections import Counter
from pathlib import Path

from rank_history import read_blobs, tree


def ensure(ok, message):
    if not ok:
        raise ValueError(message)


def load_lines(path):
    with path.open(encoding="utf-8") as f:
        for line in f:
            yield json.loads(line)


def reference_key(item):
    return item["commit"], item["path"], item["blob"]


def verify_candidate(row, refs):
    exact = {"BYTES": "sha256", "TOKENS": "tokens", "ALPHA": "alpha", "TREE": "tree"}
    signal, best, item = row["signal"], row["best"], row["file"]
    ensure(signal in {*exact, "NEAR", "BODY", "UNVERIFIED"}, "Unknown signal")
    if best:
        source = refs[reference_key(best["reference"])]
        if signal in exact:
            ensure(item[exact[signal]] == source[exact[signal]], "Exact digest mismatch")
        for metric in ("lexicalDice", "treeDice", "operationDice", "weightedDice"):
            if metric == "operationDice" and best[metric] is None:
                continue
            ensure(0 <= best[metric] <= 1, "Out-of-range similarity")
    else:
        ensure(signal in {"BODY", "UNVERIFIED"}, "Missing comparison target")
    if signal == "BODY":
        ensure(row["clones"], "Missing method origin")
    for hit in row["clones"]:
        source = refs[reference_key(hit["reference"])]
        def signatures(record, line):
            return {b["alpha"] for b in record["bodies"]
                    if b["firstLine"] == line and b["tokens"] == hit["tokens"]}
        ensure(signatures(item, hit["line"]) & signatures(source, hit["referenceLine"]),
               "Method body digest mismatch")


def verify_snapshot(folder, repo, snapshot, refs):
    sha, kind = snapshot["commit"], snapshot["kind"]
    inventory = {k.decode(): v for k, v in tree(repo, sha).items()
                 if k.lower().endswith((b".cs", b".csproj", b".props", b".targets"))}
    digests = {oid.decode(): hashlib.sha256(data).hexdigest()
               for oid, data in read_blobs(repo, set(inventory.values()))}

    def consume(item):
        path, oid = item["path"], item["blob"]
        ensure(inventory.pop(path).decode() == oid, "Wrong Git blob for " + path)
        ensure(digests[oid] == item["sha256"], "Raw SHA-256 mismatch for " + path)

    prefix = f"{kind}-{sha}"
    signals, counts = Counter(), Counter()
    for row in load_lines(folder / (prefix + ".cs.jsonl")):
        candidate = kind == "candidate"
        item = row["file"] if candidate else row
        consume(item)
        ensure(item["commit"] == sha and item["path"].lower().endswith(".cs"), "Invalid file header")
        counts.update(files=1, malformed=int(item["parseErrors"] > 0),
                      disabled=int(item["disabledRegions"] > 0), bodies=len(item["bodies"]),
                      boundApiOccurrences=item["boundApis"], invalidOperations=item["invalidOperations"])
        if candidate:
            verify_candidate(row, refs)
            signals[row["signal"]] += 1
            counts.update(clones=len(row["clones"]))
        else:
            refs[reference_key(item)] = item
    for graph in load_lines(folder / (prefix + ".graph.jsonl")):
        consume(graph)
        ensure(not graph["path"].lower().endswith(".cs"), "Source misplaced in dependency inventory")
        counts.update(projects=int(graph["path"].lower().endswith(".csproj")),
                      invalidXml=int(graph["invalidXml"]),
                      unresolvedProjectEdges=sum(e["kind"] == "ProjectReference" and e["resolvedProject"] is None
                                                 for e in graph["edges"]))
    ensure(not inventory and not snapshot["unsupported"], "Incomplete file coverage")
    ensure(signals == snapshot["signals"], "Signal totals disagree")
    for key in ("files", "malformed", "disabled", "boundApiOccurrences", "invalidOperations",
                "bodies", "clones", "projects", "invalidXml", "unresolvedProjectEdges"):
        ensure(counts[key] == snapshot[key], f"Mismatch in {key}")
    print(kind, sha, counts["files"], "C# records reconciled")


def verify(folder, manifest):
    summary = json.loads((folder / "summary.json").read_text(encoding="utf-8"))
    ensure(summary["schema"] == 1, "Unknown schema")
    expected = json.loads(manifest.read_text(encoding="utf-8"))
    ensure(set(expected) == {"reference", "candidate"} and all(expected.values()), "Empty manifest")
    ensure(all(re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", oid)
               for entries in expected.values() for oid in entries), "Full commit IDs required")
    snapshots = summary["snapshots"]
    keys = [(item["kind"], item["commit"]) for item in snapshots]
    wanted = [(kind, sha) for kind in expected for sha in expected[kind]]
    ensure(sorted(keys) == sorted(wanted), "Commit inventory differs from manifest")
    refs = {}
    for kind in ("reference", "candidate"):
        for item in snapshots:
            if item["kind"] == kind:
                verify_snapshot(folder, expected[kind][item["commit"]], item, refs)
    ensure(len({(f["sha256"], f["operations"]) for f in refs.values()})
           == summary["uniqueReferenceSignatures"], "Deduplication total mismatch")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("manifest", type=Path)
    options = parser.parse_args()
    verify(options.folder, options.manifest)
