"""Reconcile project assignments and witness inventories with a pinned local catalog.

This checks the contents of a bound scan. A separate deterministic replay is
needed to establish that semantic signatures and compiler observations agree.
"""
import argparse
from collections import Counter
import hashlib
from pathlib import Path, PurePosixPath
import re

from collect_refs import metadata_doc
from verify_records import ensure, verify


def rows(path):
    with path.open("rb") as stream:
        for line in stream:
            yield metadata_doc(line)


def closure_for(projects):
    closure = {}
    pending = set()

    def collect(name):
        if name in closure:
            return closure[name]
        ensure(name not in pending, "Cyclic project dependencies")
        pending.add(name)
        children = {edge["resolvedProject"] for edge in projects[name]["edges"]
                    if edge["kind"] == "ProjectReference" and edge["resolvedProject"] in projects}
        result = set(children)
        for child in children:
            result.update(collect(child))
        pending.remove(name)
        closure[name] = sorted(result)
        return result

    for name in projects:
        collect(name)
    return closure


def assignment(source_files, projects, links):
    directories, consumers = {}, {}
    for name in projects:
        folder = PurePosixPath(name).parent
        directories[folder] = name if folder not in directories else None
    for name, paths in links.items():
        ensure(len(set(paths)) == len(paths) and set(paths) <= source_files, "Unexpected source link")
        for path in paths:
            consumers.setdefault(path, []).append(name)
    owners = {}
    for source in source_files:
        parents = PurePosixPath(source).parents
        home = next((directories[p] for p in parents if p in directories), None)
        if home is None and len(consumers.get(source, ())) == 1:
            home = consumers[source][0]
        owners[source] = home
    return owners


def match_metadata(row, catalog, candidate):
    name = row["project"]
    aliases = catalog.get("referenceProxies", {})
    key = name if candidate else aliases.get(name, name)
    restored = catalog["projects"].get(key)
    if name is None:
        expected = "unassigned"
    elif restored is None:
        expected = "platform-only"
    else:
        expected = "candidate-restored" if candidate else "candidate-package-proxy"
    ensure(row["mode"] == expected and row["metadataProject"] == (key if restored else None),
           "Incorrect metadata attribution")
    details = restored or {}
    ensure(row["imports"] == details.get("globalNamespaces", []) and
           row["packageReferences"] == len(details.get("references", [])) and
           row["target"] == details.get("framework"), "Restored metadata disagrees with catalog")


def check_coverage(projects, catalog):
    restored, missing = set(catalog["projects"]), set(catalog["missingProjects"])
    ensure(len(missing) == len(catalog["missingProjects"]) and not restored & missing
           and restored | missing == set(projects), "Project coverage mismatch")
    for path, detail in catalog["projects"].items():
        ensure(projects[path]["sha256"] == detail["sourceSha256"], "Catalog project mismatch")


def check_snapshot(folder, snapshot, catalog):
    candidate = snapshot["kind"] == "candidate"
    prefix = snapshot["kind"] + "-" + snapshot["commit"]
    source_files = {(row["file"] if candidate else row)["path"]
                    for row in rows(folder / (prefix + ".cs.jsonl"))}
    projects = {row["path"]: row for row in rows(folder / (prefix + ".graph.jsonl"))
                if row["path"].lower().endswith(".csproj")}
    if candidate:
        ensure(snapshot["commit"] == catalog["revision"], "Wrong candidate for catalog")
        check_coverage(projects, catalog)

    scopes = list(rows(folder / (prefix + ".scopes.jsonl")))
    by_key = {row["project"]: row for row in scopes}
    ensure(len(scopes) == len(by_key) and set(by_key) - {None} == set(projects), "Scope inventory mismatch")
    owners = assignment(source_files, projects, {k: v["links"]["paths"] for k, v in by_key.items()})
    ensure((None in by_key) == (None in owners.values()), "Missing or surplus unassigned group")
    closure = closure_for(projects)
    tally = Counter()
    for name, row in by_key.items():
        match_metadata(row, catalog, candidate)
        ensure(row["projectClosure"] == closure.get(name, []), "Project closure mismatch")
        expected = {p for p, owner in owners.items() if owner == name}
        ensure(len(row["files"]) == len(expected) and set(row["files"]) == expected, "Source scope mismatch")
        edges = [e for e in projects[name]["edges"] if e["kind"] == "ProjectReference"] if name else []
        ensure(row["conditionalEdges"] == sum(e["condition"] is not None for e in edges)
               and row["unresolvedEdges"] == sum(e["resolvedProject"] not in projects for e in edges),
               "Project edge counts mismatch")
        ensure(all(type(v) is int and v > 0 for v in row["compilerErrors"].values()), "Invalid diagnostic count")
        tally[row["mode"]] += 1
        tally["unresolvedLinks"] += len(row["links"]["unresolved"])
        tally["diagnostics"] += sum(row["compilerErrors"].values())
    print(prefix, dict(sorted(tally.items())))


def reconcile(folder, manifest, inventory):
    verify(folder, manifest)
    raw = inventory.read_bytes()
    catalog = metadata_doc(raw)
    binding = metadata_doc((folder / "binding.json").read_bytes())
    ensure(binding["schema"] == 1 and binding["catalogHash"] == hashlib.sha256(raw).hexdigest(),
           "Incorrect binding catalog")
    ensure(binding["revision"] == catalog["revision"] and
           binding["restoredProjects"] == len(catalog["projects"]) and
           binding["missingProjects"] == catalog["missingProjects"] and
           binding["assemblies"] == len(catalog["assemblies"]), "Binding header mismatch")
    platform = binding["platformReferences"]
    ensure(platform is None or platform and all(re.fullmatch("[a-f0-9]{64}", v) for v in platform.values()),
           "Invalid platform manifest")
    summary = metadata_doc((folder / "summary.json").read_bytes())
    for snapshot in summary["snapshots"]:
        check_snapshot(folder, snapshot, catalog)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("inventory", type=Path)
    args = parser.parse_args()
    reconcile(args.folder, args.manifest, args.inventory)
