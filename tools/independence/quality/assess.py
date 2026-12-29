"""Read-only public quality assessment. This tool has no approval or publishing path."""
from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
from xml.etree import ElementTree
from zipfile import BadZipFile

from distribution import local, packages
from evidence import BASE, Reader, check, digest, git_id, jobs
from performance import performance
from review import capture, compare, positive_controls, semantic, source, web

REJECTED = "NOT INDEPENDENT"
INCOMPLETE = "VERIFICATION INCOMPLETE"
AREAS = ("origin", "dependenciesAndLicenses", "behavior", "security", "tenantAndDataIntegrity",
         "verificationAndCoverage", "compatibility", "upgradeAndRecovery", "performance", "deliveryAndOperations")


def component(path):
    p = path.split("/")
    if len(p) == 1:
        return "Root files"
    if p[0] in ("clients", ".github"):
        return ("Client" if p[0] == "clients" else "Delivery") + " / " + p[1]
    labels = {"Modules": "Module", "BuildingBlocks": "Framework", "Tests": "Test", "Host": "Host", "Tools": "Tools"}
    if p[0] == "src" and p[1] in labels and len(p) >= 3:
        return labels[p[1]] + " / " + p[2]
    if p[:2] == ["tools", "independence"] and len(p) >= 3:
        return "Review / " + p[2]
    return p[0]


def matrix(inventory, origin, scan, cs, contracts, hosted):
    files = Counter(component(p) for p in inventory)
    confirmed = Counter(component(x["currentPath"]) for x in origin["retained"])
    identity = Counter(component(x["path"]) for x in scan["operational"])
    violations = Counter(component(x["path"]) for x in scan["violations"])
    clones = Counter()
    for path, row in cs.items():
        clones[component(path)] += len(row["clones"])
    delta = Counter(x["owner"] for x in contracts["routeChanges"])
    result = {}
    for key in sorted(files):
        row = {"files": files[key], "retained": confirmed[key], "operational": identity[key],
               "violations": violations[key], "bodySignals": clones[key], "scoreOutOf10": None,
               "decision": REJECTED if confirmed[key] or identity[key] or violations[key] else INCOMPLETE}
        if key.startswith("Module / "):
            name = key.split(" / ")[1]
            row.update(routes=contracts["routeOwners"].get(name, 0), changedRoutes=delta[name],
                       namedSuitePassed={run: data["suites"][name + ".Tests"]["passed"]
                                         for run, data in hosted["measurements"].items()
                                         if name + ".Tests" in data["suites"]})
        row["changedFileCoverage"] = {
            run: {path: counts for path, counts in data["scope"].items() if component(path) == key}
            for run, data in hosted["measurements"].items()
            if any(component(p) == key for p in data["scope"])}
        result[key] = row
    check(sum(row["files"] for row in result.values()) == len(inventory), "incomplete component coverage")
    return result


def probe(reader, controls):
    matches, unavailable = [], []
    for item in controls:
        try:
            raw = reader.show(reader.subject, item["path"])
        except subprocess.CalledProcessError:
            unavailable.append(item["path"])
            continue
        if git_id(b"blob", raw) == item["oid"] and digest(raw) == item["sourceSha256"]:
            matches.append({**item, "currentPath": item["path"]})
    return {"retained": matches, "unavailablePaths": unavailable, "historicalControlCount": len(controls),
            "fullInventoryReviewed": False, "renamedFilesChecked": False}


def assess(reader, args):
    controls = positive_controls(reader)
    raw = reader.show(reader.subject, "src/GhaylStack.slnx")
    check(b"<!DOCTYPE" not in raw.upper(), "unknown project metadata")
    projects = [PurePosixPath(x.get("Path")).stem for x in ElementTree.fromstring(raw).iter("Project")
                if x.get("Path", "").startswith("Tests/") and x.get("Path").endswith(".csproj")]
    check(len(set(projects)) == len(projects) > 0, "missing or duplicate tests")
    result = {"schema": 1, "reviewerRole": "30", "subject": reader.subject, "baseline": BASE,
              "scope": "public repository", "mode": "probe" if args.probe else "assessment",
              "releaseAuthorized": False, "committeeApproval": False, "developerApproval": False,
              "sensitiveCoverage": None, "quality": {key: None for key in AREAS}, "scoreOutOf10": None,
              "qualityStatus": "WITHHELD", "minimumScore": 9.5, "minimumSensitiveCoveragePercent": 90,
              "limitations": ["No approval path", "No external attestation verification",
                              "No organization-wide inventory clearance", "No complete sensitive denominator",
                              "No complete artifact or licensing review", "No adopted performance limits"]}
    inventory = None
    if args.probe:
        origin = probe(reader, controls)
    else:
        check(re.fullmatch(r"(?:scan|rescan-\d+)\.json", args.scan), "invalid scan label")
        inventory, scan, origin = source(reader, controls, args.scan)
        check(git_id(b"blob", raw) == inventory["src/GhaylStack.slnx"]["oid"], "wrong solution")
        result["semantic"], cs = semantic(reader, inventory)
        result["web"] = web(reader, inventory)
        base = capture(reader, "baseline-v3", BASE)
        candidate = capture(reader, args.contracts, reader.subject)
        contracts = result["contracts"] = compare(base, candidate)
        check(sorted(projects) == contracts["testProjects"], "project inventory mismatch")
        if reader.path("packages/" + reader.subject + "/manifest.json").is_file():
            result["localPackages"] = packages(reader, inventory, origin["tree"], origin["retained"])
        else:
            result["localPackages"] = None
    result["origin"] = origin
    if args.local:
        result["localDiagnostic"] = local(reader, args.local)
    hosted = result["hosted"] = jobs(reader, inventory, projects)
    result["performance"] = {
        x["run"]: performance(reader, x) for x in hosted["jobs"] if x["scope"] == "performance"
        and x["result"] == "success" and reader.path("github/" + x["run"] + "-performance.jsonl").is_file()}
    if not args.probe:
        result["components"] = matrix(inventory, origin, scan, cs, contracts, hosted)
    reasons = []
    if origin["retained"]:
        reasons.append("Git-identical reviewed implementation remains")
    if origin.get("gateOperational") or origin.get("gateViolations") or origin.get("gatePositives"):
        reasons.append("Adverse identity or provenance scan")
    if any(job["result"] == "failure" for job in hosted["jobs"]):
        reasons.append("Adverse hosted observations require resolution and replay")
    kit = (result.get("localPackages") or {}).get("GhaylStack.NET.StarterKit", {})
    if kit.get("inheritedInTemplate"):
        reasons.append("Reviewed implementation distributed in local template")
    result["reasons"] = reasons
    result["decision"] = REJECTED if reasons else INCOMPLETE
    result["gitObjectSha256"] = {path: digest(data) for path, data in reader.blobs.items()}
    result["evidenceSha256"] = reader.receipts
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, required=True)
    parser.add_argument("--evidence", type=Path, required=True)
    parser.add_argument("--subject", required=True)
    parser.add_argument("--scan", default="rescan-33.json")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--contracts")
    mode.add_argument("--probe", action="store_true")
    parser.add_argument("--local")
    parser.add_argument("--write", action="store_true", help="Write a revision-specific JSON receipt")
    args = parser.parse_args()
    try:
        reader = Reader(args.evidence, args.repo, args.subject)
        report = assess(reader, args)
        raw = json.dumps(report, indent=2, sort_keys=True, allow_nan=False) + "\n"
        if args.write:
            name = "probe.json" if args.probe else "assessment.json"
            target = reader.path(f"quality/{reader.subject}/{name}")
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(raw.encode())
            print(json.dumps({"subject": reader.subject, "decision": report["decision"],
                              "retained": len(report["origin"]["retained"]), "jobs": report["hosted"]["results"],
                              "scoreOutOf10": None, "releaseAuthorized": False, "receiptSha256": digest(raw.encode())}))
        else:
            print(raw, end="")
        return 1 if report["decision"] == REJECTED else 2
    except (ValueError, IndexError, TypeError, AttributeError, KeyError, ArithmeticError,
            OSError, subprocess.SubprocessError, ElementTree.ParseError, BadZipFile) as exc:
        print(json.dumps({"decision": INCOMPLETE, "releaseAuthorized": False,
                          "error": type(exc).__name__, "reason": str(exc) if type(exc) is ValueError else "invalid input"}),
              file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
