"""Independent consistency checks for origin, semantic and behavior records."""
from collections import Counter
import json
from pathlib import PurePosixPath
import re

from evidence import BASE, CONTROL, IMPORT, REF, REFERENCES, check, digest, git_id, identifier, index, number, root_oid


def positive_controls(reader):
    """The reference corpus is diagnostic. Re-read local Git objects for every actual positive."""
    name = f"gate-{CONTROL}/reviewed-comparisons.json"
    controls = reader.json(name)
    check(reader.receipts[name] == "4bcd29379d6675f6f9227ca7a5ec52456e9aad0da8e73844186ccdc1330150f6",
          "control set changed")
    references = index(reader.rows(f"roslyn/subject-{CONTROL}/reference-{REF}.cs.jsonl"), "path")
    candidates = index(reader.rows(f"roslyn/subject-{CONTROL}/candidate-{CONTROL}.cs.jsonl"),
                       lambda r: r["file"]["path"])
    result = []
    for path, entry in index(controls, "path").items():
        check(entry["base"] == BASE and entry["anchor"] == IMPORT and entry["reference_sha"] == REF,
              "wrong control pins")
        old = reader.show(BASE, path)
        check(old == reader.show(IMPORT, path), "control differs at attributed import")
        oid = git_id(b"blob", old)
        check(oid == entry["candidate_oid"] == entry["anchor_oid"], "control object mismatch")
        normalized = old.removeprefix(b"\xef\xbb\xbf").replace(b"\r\n", b"\n").replace(b"GhaylStack", b"<alias>")
        check(digest(normalized) == entry["normalized_sha256"] and len(old) == entry["bytes"],
              "control digest mismatch")
        ref, local = references[entry["reference"]], candidates[path]["file"]
        check(ref["commit"] == REF and ref["blob"] == entry["reference_oid"]
              and local["commit"] == CONTROL and local["blob"] == oid and local["sha256"] == digest(old)
              and entry["clones"] == len(candidates[path]["clones"]) > 0
              and all(local[k] == ref[k] for k in ("alpha", "tree", "bodies")), "control signatures differ")
        result.append({"path": path, "oid": oid, "sourceSha256": digest(old),
                       "referenceOid": ref["blob"], "referencePath": ref["path"],
                       "referenceSha256": identifier(ref["sha256"], 64), "bodySignals": entry["clones"]})
    check(len(result) == 28, "missing historical controls")
    return result


def source(reader, controls, scan_file):
    sha = reader.subject
    gate = f"gate-{sha}"
    inventory = reader.json(f"{gate}/tree.json")
    report = reader.json(f"{gate}/{scan_file}")
    tree = root_oid(inventory)
    check(report["commit"] == sha and report["base"] == BASE and report["tree"] == tree
          and report["files"] == len(inventory), "wrong gate subject or tree")
    if sha == CONTROL:
        check(tree == "76a2d3b4537b4f3a08d2a3c83f9c601070c9047d" and report["reviewedFingerprints"] == 33,
              "wrong control tree or outdated rescan")

    def read(path):
        raw = reader.show(sha, path)
        check(git_id(b"blob", raw) == inventory[path]["oid"], "candidate object mismatch")
        return raw

    positives = {x["oid"]: x for x in controls}
    retained = []
    for path, item in inventory.items():
        if item["oid"] in positives:
            prior = positives[item["oid"]]
            check(digest(read(path)) == prior["sourceSha256"], "candidate control differs")
            retained.append({**prior, "currentPath": path})
    check({x["currentPath"] for x in retained} <= set(report["inherited"]), "rescan missed a known positive")
    identities = []
    for kind in ("operational", "violations"):
        for issue in report[kind]:
            path = issue["path"]
            if "fingerprint" not in issue:
                continue
            body = read(path).decode("utf-8-sig").splitlines()
            n = number(issue["line"])
            check(n <= len(body) and issue["fingerprint"] == (digest(body[n - 1].strip().encode()) if n else "path"),
                  "identity location mismatch")
            identities.append((path, n))
    check(len(set(identities)) == len(identities), "duplicate identity location")
    legal = ["LICENSE", "NOTICE", "THIRD-PARTY-NOTICES.md", "src/ThirdParty/Finbuckle/LICENSE"]
    kept = {p: reader.show(BASE, p).replace(b"\r\n", b"\n").strip() in
            read(p).replace(b"\r\n", b"\n") for p in legal}
    result = {"tree": tree, "files": len(inventory), "base": BASE, "import": IMPORT, "reference": REF,
              "referenceBytesRehashed": False, "historicalControlCount": len(controls),
              "retained": retained, "gatePositives": report["inherited"],
              "gateReviewed": report.get("reviewedFingerprints"), "gateOperational": len(report["operational"]),
              "gateViolations": len(report["violations"]), "gateIdentityLocationsRehashed": len(identities),
              "gateViolationTypes": dict(Counter(row["reason"] for row in report["violations"])),
              "operationalFiles": len({row["path"] for row in report["operational"]}),
              "noticeTextsRetained": kept, "historicalMigrationsReported": report["migrations"],
              "attributionAndRedistributionCleared": False}
    return inventory, report, result


def semantic(reader, inventory):
    sha = reader.subject
    root = f"roslyn/subject-{sha}"
    summary = reader.json(f"{root}/summary.json")
    (snapshot,) = [x for x in summary["snapshots"] if x["kind"] == "candidate"]
    check(snapshot["commit"] == sha and {x["commit"] for x in summary["snapshots"]
          if x["kind"] == "reference"} == REFERENCES, "wrong semantic reference set")
    cs = index(reader.rows(f"{root}/candidate-{sha}.cs.jsonl"), lambda x: x["file"]["path"])
    graph = index(reader.rows(f"{root}/candidate-{sha}.graph.jsonl"), "path")
    projects = {p for p in inventory if p.endswith(".csproj")}
    check({p for p in inventory if p.endswith(".cs")} == set(cs) and
          {p for p in graph if p.endswith(".csproj")} == projects, "incomplete C# inventory")
    for path, row in cs.items():
        check(row["file"]["commit"] == sha and row["file"]["blob"] == inventory[path]["oid"],
              "wrong C# source")
    unresolved = []
    for path, row in graph.items():
        check(row["blob"] == inventory[path]["oid"], "wrong project object")
        for edge in row["edges"]:
            if edge["kind"] == "ProjectReference" and edge["resolvedProject"] not in projects:
                unresolved.append({"project": path, "target": edge["include"]})
    totals = {"files": len(cs), "projects": len(projects), "unresolvedProjectEdges": len(unresolved),
              "signals": dict(Counter(row["signal"] for row in cs.values())),
              "bodies": sum(len(row["file"]["bodies"]) for row in cs.values()),
              "clones": sum(len(row["clones"]) for row in cs.values()),
              "invalidOperations": sum(number(row["file"]["invalidOperations"]) for row in cs.values())}
    check(all(snapshot[k] == v for k, v in totals.items()), "semantic summary differs")
    return {**totals, "unresolved": unresolved}, cs


def web(reader, inventory):
    name = f"web/subject-{reader.subject}/ghaylstack"
    meta = reader.json(name + ".json")
    rows = index(reader.rows(name + ".jsonl"), "path")
    check(reader.receipts[name + ".jsonl"] == meta["digest"] and meta["commit"] == reader.subject and
          meta["name"] == "ghaylstack" and set(meta["references"]) == REFERENCES, "wrong web ledger")
    check(set(rows) == set(inventory) and len(rows) == meta["paths"] and
          all(rows[p][key] == item[key] for p, item in inventory.items() for key in ("mode", "oid")),
          "web ledger differs from Git inventory")
    scripts = Counter(x["classification"] for x in rows.values() if "nodes" in x)
    check(scripts == meta["scripts"] and Counter(x["classification"] for x in rows.values()) == meta["counts"],
          "web signal mismatch")
    return {"inventory": len(rows), "scripts": sum(scripts.values()), "signals": dict(scripts)}


def capture(reader, folder, sha):
    check(re.fullmatch(r"[A-Za-z0-9_-]+", folder), "invalid capture label")
    root = "contracts/" + folder
    manifest = reader.json(root + "/manifest.json")
    check(manifest["commit"] == sha and manifest["prebuilt"] is False and manifest["schema"] == 1
          and manifest["toolSources"] and manifest["assemblies"] and identifier(manifest["probe"], 64),
          "wrong contract capture")
    check(set(manifest["files"]) == {"routes", "clients", "sources", "behavior"}, "incomplete capture")
    data = {"manifest": manifest}
    for key, expected in manifest["files"].items():
        name = root + "/" + key + ".json"
        data[key] = reader.json(name)
        check(reader.receipts[name] == expected and data[key], "contract digest mismatch")
    for key in ("toolSources", "assemblies"):
        for value in manifest[key].values():
            identifier(value, 64)
    return data


def differences(before, after):
    base = Counter(json.dumps(x, sort_keys=True) for x in before)
    current = Counter(json.dumps(x, sort_keys=True) for x in after)
    return {"baseline": len(before), "candidate": len(after), "removedOrChanged": sum((base-current).values()),
            "addedOrChanged": sum((current-base).values())}


def compare(before, after):
    check(before["manifest"]["toolSources"] == after["manifest"]["toolSources"], "different probe sources")
    old_checks, new_checks = (index(x["behavior"], "id") for x in (before, after))
    check(all(type(x["passed"]) is bool for c in (old_checks, new_checks) for x in c.values()),
          "invalid behavior result")
    routes_a, routes_b = (index(c["routes"]["routes"], lambda x: (" ".join(x["methods"]), x["path"]))
                          for c in (before, after))
    changed = []
    for key in sorted(routes_a.keys() & routes_b.keys()):
        a, b = routes_a[key], routes_b[key]
        if a != b:
            changed.append({"method": key[0], "path": key[1], "owner": b["owner"],
                            "changed": sorted(k for k in a.keys() | b.keys()
                                              if k not in a or k not in b or a[k] != b[k])})
    structural = {key: differences(before[t][key], after[t][key]) for t, keys in (
        ("routes", ("modules", "routes", "handlers", "contracts")),
        ("clients", ("calls", "catalogs", "screens", "mobilePermissions"))) for key in keys}
    call_keys = [[(r["app"], r["method"], r["path"]) for r in c["clients"]["calls"]] for c in (before, after)]
    return {"toolSourcesIdentical": True, "probeBinaryIdentical": before["manifest"]["probe"] == after["manifest"]["probe"],
            "behavior": {"total": len(new_checks), "passed": sum(v["passed"] for v in new_checks.values()),
                         "failed": sorted(k for k, v in new_checks.items() if not v["passed"]),
                         "absent": sorted(old_checks.keys()-new_checks.keys()),
                         "fixed": sorted(k for k in old_checks.keys() & new_checks.keys()
                                         if not old_checks[k]["passed"] and new_checks[k]["passed"])},
            "inventory": structural, "callTargetOccurrences": differences(*call_keys),
            "anonymousProbes": dict(Counter(x["anonymousProbe"] for x in routes_b.values())),
            "routeOwners": dict(Counter(x["owner"] for x in routes_b.values())),
            "routeChanges": changed, "absentRoutes": sorted(routes_a.keys()-routes_b.keys()),
            "addedRoutes": sorted(routes_b.keys()-routes_a.keys()),
            "changedDeclarations": [k for k in ("cli", "template", "apiModules", "migratorModules",
                                                 "migrationFiles", "hostRoutes", "strictParsing")
                                    if before["sources"][k] != after["sources"][k]],
            "testProjects": sorted(PurePosixPath(p).stem for p in after["sources"]["testProjects"])}
