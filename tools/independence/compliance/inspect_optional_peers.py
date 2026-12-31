"""Explain missing optional peers in a previously replayed, pinned audit observation.

Supply --repo, the full --commit, the observation directory and --summary-sha256
from the independent replay. Redirect stdout outside that directory, or use
--check FILE to compare an existing diagnostic. Exit 0 means the diagnostic
was produced or matched. Only audit.py determines the original audit status.

The allRequestsSha256 input is model.encode of the ordered list of parent
records with requests, before filtering and adding lockTargets. Order by lock
path, parent location and then declaration group and request key. Each lookup
ends at its first selected slot or the last candidate at the lock root.

Details require an unresolved package with only optional peer misses. The
parent and every selected slot must be reachable, versioned, and pinned by
SHA-256 or stronger at the default registry. No archive is downloaded or run.
"""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from pathlib import Path
import os
import posixpath
import stat
import re
import subprocess
import sys

from audit import source_rows, validate
from graph import DEPENDENCY_EVIDENCE, Inventory, graph_input, label
from javascript import links, npm, safe_requirement
from model import MAIN, Tree, check, encode, safe_relative, sha, strict, table

KEY = re.compile(r"(?:@[\w.~+-]+/)?[\w.~+-]+", re.ASCII)
OPTIONAL_PEER = "peerDependencies-optional"
REGISTRY_ARCHIVE = re.compile(
    r"https://registry\.npmjs\.org/(?:@[\w~-][\w.~-]*/)?[\w~-][\w.~-]*/-/[\w~-][\w.+~-]*\.tgz",
    re.ASCII,
)
NPM_ALIAS = re.compile(r"npm:(?:@[\w~-][\w.~-]*/)?[\w~-][\w.~-]*(?:@[\w.*^~+-]+)?", re.ASCII)


def display_requirement(value):
    """Do not propagate source locations from historical lock observations."""
    if NPM_ALIAS.fullmatch(value):
        return value
    if not re.fullmatch(r"[a-zA-Z0-9*^=<|>.~+ -]+", value) or value.startswith(("npm:", ".")):
        return "source-reference-sha256-" + sha(value.encode())
    return safe_requirement(value)


def ordinary(path, directory=False):
    """Inspect local, stationary evidence only. Reject links throughout the chain."""
    path = path.absolute()
    check(".." not in path.parts, "unexpected parent reference")
    if os.name == "nt":
        check(re.fullmatch(r"[A-Za-z]:", path.drive) and all(":" not in p for p in path.parts[1:]),
              "expected a local drive path")
    for current in (*reversed(path.parents), path):
        meta = current.lstat()
        check(not stat.S_ISLNK(meta.st_mode) and
              not getattr(meta, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT,
              "linked input")
    check((stat.S_ISDIR if directory else stat.S_ISREG)(meta.st_mode), "invalid input type")
    check(path.resolve(strict=True) == path, "redirected input")
    return path


def enclosing(location):
    return location.rpartition("node_modules/")[0].rstrip("/")


def lookup(packages, location, key, peer):
    """A peer starts outside the consumer. Scopes and package names form one slot."""
    check(safe_relative(key) and KEY.fullmatch(key), "invalid npm request key")
    scope = enclosing(location) if peer else location
    chain = []
    while True:
        candidate = posixpath.join(scope, "node_modules", key)
        chain.append(candidate)
        if candidate in packages:
            return chain, candidate
        if not scope:
            return chain, None
        scope = enclosing(scope)


def replay(tree, files, digest):
    check(sha(files["summary.json"]) == digest, "observation pin mismatch")
    validate(files)
    summary = strict(files["summary.json"])
    check(summary["repository"] == tree.name == MAIN and summary["commit"] == tree.commit
          and summary["tree"] == tree.tree, "observation subject mismatch")
    check(summary["status"] == "VERIFICATION INCOMPLETE" and summary["signed"] is False
          and summary["buildIdentity"] == "unverified", "unexpected observation status")
    tracked = ((path, *tree.entries[path], sha(raw), len(raw)) for path, raw in tree.files.items())
    check(files["files.csv"] == table(Inventory.COLUMNS["files"].split(), tracked), "Git inventory drift")
    report = Inventory(tree)
    npm(report)
    check(report.counts["npmLocks"] and not any(code in {
        "npm-manifest-lock-drift", "orphan-npm-lock", "npm-workspaces-unverified", "missing-npm-lock"
    } for code, *_ in report.rows["gaps"]), "missing or inconsistent npm inputs")
    check(report.extra.get("npm-observed.csv") == files.get("npm-observed.csv"), "npm observation drift")
    components = {c["bom-ref"]: c for c in strict(files["sbom.cdx.json"])["components"]}
    check(all(components.get(ref) == c for ref, c in report.components.items()), "npm component drift")
    for key in ("licenses", "edges"):
        # Compare serialized rows, including CSV formula escaping of exact requirements.
        expected = {key + ".csv": table(report.COLUMNS[key].split(), report.rows[key])}
        if key == "licenses":
            actual = [r for r in source_rows(files, key)
                      if r[1] == "npm-manifest" or (r[1] == "npm" and r[6] != "docker-patch")]
        else:
            actual = [r for r in source_rows(files, key) if r[1] in report.components
                      or r[2] in report.components or posixpath.basename(r[0]) == "package-lock.json"]
        check(actual == source_rows(expected, key), "npm " + key + " drift")
    return report


def inspect_lock(report, path, partial, disconnected):
    raw = report.t.files[path]
    body = strict(raw)
    check(type(body["lockfileVersion"]) is int, "invalid lock version")
    packages = body["packages"]
    manifest = posixpath.join(posixpath.dirname(path), "package.json")
    refs, trusted = {}, set()
    for ref, kind, _, _, context, loc, *_, integrity in report.rows["licenses"]:
        if kind == "npm-manifest" and context == manifest:
            refs[""] = ref
        elif kind == "npm" and context == path:
            refs[loc] = ref
            source, valid = graph_input(report.components[ref])
            resolved = packages[loc].get("resolved", "")
            if (valid and source == "npm-lock-package" and ref not in disconnected
                    and integrity.startswith(("sha256:", "sha384:", "sha512:"))
                    and isinstance(resolved, str) and REGISTRY_ARCHIVE.fullmatch(resolved)):
                trusted.add(ref)
    check(refs.keys() == packages.keys(), "missing lock occurrence")
    parents, records, edges = [], [], []
    for loc, item in sorted(packages.items()):
        if loc:
            key = loc.rpartition("node_modules/")[2]
            scope = enclosing(loc)
            check(scope in packages and KEY.fullmatch(key)
                  and loc == posixpath.join(scope, "node_modules", key), "invalid or missing parent slot")
        ref = refs[loc]
        requests, targets, missing = [], set(), Counter()
        for group, key, requirement, optional in sorted(links(item)):
            check(type(optional) is bool and label(requirement)
                  and requirement.upper() not in {"UNKNOWN", "UNVERIFIED", "NOASSERTION", "NONE"},
                  "unknown npm request or optionality")
            chain, slot = lookup(packages, loc, key, group == "peerDependencies")
            relation = group + ("-optional" if optional else "")
            child = refs[slot] if slot else ""
            selected = None
            if child:
                targets.add(child)
                selected = {"ref": child, "location": slot, "version": packages[slot].get("version")}
            else:
                missing[relation] += 1
            request = safe_requirement(requirement)
            edges.append((path, ref, child, relation, key, request))
            requests.append({"group": group, "key": key, "requirement": display_requirement(requirement),
                             "optional": optional,
                             "lookup": chain, "selected": selected})
        if not requests:
            continue
        record = {"lock": path, "parent": ref, "location": loc, "requests": requests}
        records.append(record)
        if set(missing) != {OPTIONAL_PEER} or ref not in trusted or not targets <= trusted:
            continue
        entry = partial.get(ref, {})
        check(entry.get("status") == "unresolved" and entry.get("basis") == "npm-lock-package"
              and entry.get("unresolvedByRelation") == missing and entry.get("knownTargets", []) == sorted(targets),
              "optional peer evidence drift")
        parents.append({**record, "lockTargets": sorted(targets)})
    lock = {"path": path, "sha256": sha(raw), "manifestSha256": sha(report.t.files[manifest]), "parents": parents}
    return lock, records, edges


def diagnose(tree, files, digest):
    report = replay(tree, files, digest)
    evidence = strict(files[DEPENDENCY_EVIDENCE])
    partial = {row["ref"]: row for row in evidence["incompleteSets"]}
    disconnected = set(evidence["rootReachability"]["unreachable"])
    locks, records, edges = [], [], []
    for path in sorted(tree.files):
        if posixpath.basename(path) == "package-lock.json":
            lock, parents, requests = inspect_lock(report, path, partial, disconnected)
            locks.append(lock)
            records.extend(parents)
            edges.extend(requests)
    check(Counter(edges) == Counter(r for r in report.rows["edges"] if r[3] != "npm-manifest"),
          "lookup walk differs from npm requests")
    totals = defaultdict(lambda: {"selected": 0, "absent": 0})
    for _, _, child, relation, _, _ in edges:
        totals[relation]["selected" if child else "absent"] += 1
    return encode({
        "schema": "ghayl.compliance.optional-peer-lookups.v1",
        "scope": ("Source lock slots only. Installation, range compatibility, images and delivery remain unverified. "
                  "Empty lockTargets never establish a leaf. All audit gaps and release blockers stand."),
        "commit": tree.commit, "tree": tree.tree, "summarySha256": digest,
        "allRequestsSha256": sha(encode(records)), "requestsByRelation": totals, "locks": locks,
    }, pretty=True)


def read_observation(folder, digest):
    folder = ordinary(folder, directory=True)
    paths = {path.name: ordinary(path) for path in folder.iterdir()}
    summary = paths.pop("summary.json").read_bytes()
    check(sha(summary) == digest, "observation pin mismatch")
    check(paths.keys() == strict(summary)["files"].keys(), "unexpected observation files")
    return {"summary.json": summary, **{key: path.read_bytes() for key, path in paths.items()}}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--repo", type=Path, required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--observation", type=Path, required=True)
    parser.add_argument("--summary-sha256", required=True)
    parser.add_argument("--check", type=Path)
    args = parser.parse_args()
    try:
        files = read_observation(args.observation, args.summary_sha256)
        result = diagnose(Tree.load(args.repo, MAIN, args.commit), files, args.summary_sha256)
        if args.check:
            check(ordinary(args.check).read_bytes() == result, "diagnostic mismatch")
        else:
            sys.stdout.buffer.write(result)
    except (KeyError, IndexError, AttributeError, ValueError, TypeError, OSError, subprocess.SubprocessError) as err:
        reason = str(err) if type(err) is ValueError else type(err).__name__
        print("Optional peer diagnostic failed:", reason, file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
