"""Read local public evidence for a single commit. Does not certify or sign."""
import argparse
import json
from pathlib import Path
import re
import subprocess
from xml.etree import ElementTree as ET

from hosted import workflow
from records import CLASSES, audit, coverage, decode, full_sha, record, require, test_run

INVALID = (ValueError, OSError, TypeError, KeyError, IndexError, AttributeError, ET.ParseError,
           RecursionError, subprocess.SubprocessError)
BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
CLIENTS = {"admin", "dashboard", "mobile"}
TOOLS = ("restore", "build", "admin-ci", "dashboard-ci", "mobile-ci")


def git(repo, *args):
    return subprocess.check_output(["git", "-C", str(repo), "--no-replace-objects", "--no-lazy-fetch", *args],
                                   stderr=subprocess.DEVNULL, timeout=45).decode("utf-8")


def source(repo, subject):
    require(full_sha(subject))
    commit, tree = git(repo, "show", "--no-patch", "--format=%H %T", subject).strip().split()
    require(commit == subject and full_sha(tree))
    contents = git(repo, "show", subject + ":src/GhaylStack.slnx")
    require("<!DOCTYPE" not in contents)
    paths = ["src/" + p.attrib["Path"].replace("\\", "/") for p in ET.fromstring(contents).iter("Project")]
    tracked = set(git(repo, "ls-tree", "-r", "--name-only", subject).splitlines())
    require(paths and len(set(paths)) == len(paths) and set(paths) <= tracked)
    require({x for x in tracked if x.endswith("package-lock.json")} ==
            {"clients/" + client + "/package-lock.json" for client in CLIENTS})
    outside = sorted(p for p in tracked if p.endswith(".csproj") and p not in paths)
    return tree, set(paths), outside


def prerequisite(folder, subject, name):
    meta, _, result = record(folder, name, subject)
    cmd = meta["command"]
    if name in ("restore", "build"):
        require(meta["cwd"] == "." and cmd[:3] == ["dotnet", name, "src/GhaylStack.slnx"])
        if name == "build":
            require(cmd[3:5] == ["-c", "Release"] and "-warnaserror" in cmd)
    else:
        require(meta["cwd"] == "clients/" + name.removesuffix("-ci") and cmd[0] in ("npm.cmd", "npm"))
        require(cmd[1] == "ci" and not any(x.startswith("--omit") for x in cmd))
    return result


def saved_run(evidence, subject, run, scope):
    require(type(run) is int and run > 0)
    return workflow((evidence / "github" / f"{run}.json").read_bytes(), subject, run, scope)


def inspect(evidence, repo, subject, runset, containers=None, rehearsal=None):
    require(re.fullmatch("[a-zA-Z0-9_-]+", runset))
    tree, projects, outside = source(repo, subject)
    folder = evidence / "checks" / runset
    findings = {}
    issues = ["projects outside solution need separate dependency review"] if outside else []

    def check(key, fn, *args):
        try:
            observed = fn(*args)
        except FileNotFoundError:
            issues.append(key + " missing")
            return
        except INVALID:
            issues.append(key + " inconsistent")
            return
        findings[key] = observed
        if observed.get("exit") or observed.get("complete") is False:
            issues.append(key + " incomplete or failed")
        if observed.get("high") or observed.get("critical"):
            issues.append(key + " high or critical findings")

    for name in TOOLS:
        check(name, prerequisite, folder, subject, name)
    for scope in sorted(CLIENTS | {"nuget"}):
        check(scope + "-audit", audit, folder, subject, scope, projects)
    suites = set(CLASSES)
    for path in folder.glob("*.Tests.json"):
        if re.fullmatch(r"[A-Za-z0-9.]+\.Tests\.json", path.name):
            suites.add(path.name.removesuffix(".Tests.json"))
    for suite in sorted(suites):
        check(suite + ".Tests", test_run, folder, subject, suite + ".Tests")
    check("coverage", coverage, folder, subject, findings)
    for scope, run in (("containers", containers), ("rehearsal", rehearsal)):
        if run is None:
            issues.append(scope + " missing")
        else:
            check(scope, saved_run, evidence, subject, run, scope)
    return {"repository": "GhaylStack/ghaylstack", "subject": subject, "tree": tree, "runset": runset,
            "solutionProjects": len(projects), "outsideSolution": outside, "observations": findings, "issues": issues}


# Separately attributed historical observations. Never carry findings or clearance across commits.
def history(evidence, repo, subject):
    pins = decode(git(repo, "show", subject + ":tools/independence/census/baseline.json"))
    public = {p["repository_full_name"].split("/")[1]: p["commit"] for p in pins if p["visibility"] == "public"
              and re.fullmatch("GhaylStack/[a-zA-Z0-9.-]+", p["repository_full_name"])}
    require(len(public) == len(pins) and public["ghaylstack"] == BASE)
    web = {"admin", "dashboard"}
    profiles = {}
    for key in ("ai", "assets", "docs", "fleet", "flow", "geo", "insight", "projects", "shield", "studio"):
        slug = "ghayl-" + key
        scopes = {"nuget"} | (web if key not in ("shield", "studio") else set())
        if key == "fleet":
            scopes.add("mobile")
        profiles[slug + "-base"] = (public[slug], scopes)
    profiles.update({
        "security": ("60b4164ad59a260cd3f79aa3dd42f936369b44ff", {"nuget", "mobile"}),
        "ghayl-ai-patched-lock": ("2a4edb63eb909dbd58dd35ba752cef2e96a18ec3", {"nuget"}),
        "ghayl-ai-security": ("da0b8cdb7b23169a08c474029a1586a92e34ec0a", {"nuget"}),
        "ghayl-fleet-security": ("65bdd6b81e822f2c504f04b612cdd347323192da", {"nuget", "mobile"}),
    })
    reports = {}
    for runset, (sha, scopes) in profiles.items():
        folder = evidence / "checks" / runset
        row = {"subject": sha, "audits": {}}
        for scope in sorted(scopes):
            try:
                row["audits"][scope] = audit(folder, sha, scope)
            except INVALID:
                row["audits"][scope] = {"error": "missing or inconsistent"}
        try:
            row["restoreExit"] = record(folder, "restore", sha)[2]["exit"]
        except INVALID:
            row["restoreExit"] = None
        reports[runset] = row
    return reports


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository", type=Path, default=Path("."))
    parser.add_argument("--evidence", type=Path, required=True)
    parser.add_argument("--subject", required=True)
    parser.add_argument("--checks", required=True, help="Single directory name within evidence/checks")
    parser.add_argument("--containers", type=int)
    parser.add_argument("--rehearsal", type=int)
    parser.add_argument("--history", action="store_true")
    args = parser.parse_args()
    try:
        report = inspect(args.evidence, args.repository, args.subject, args.checks, args.containers, args.rehearsal)
        if args.history:
            report["historicalOnly"] = history(args.evidence, args.repository, args.subject)
    except INVALID:
        print(json.dumps({"review": "WITHHELD", "issues": ["source or input cannot be verified"]}))
        return 2
    report["review"] = "WITHHELD"
    report["externalVerificationRequired"] = [
        "Attest the workflow origin, commit, tree, build graph, dependencies and raw test artifacts independently.",
        "Resolve public scope, coverage, protected-data and release evidence requirements with independent reviewers."
    ]
    print(json.dumps(report, indent=2, sort_keys=True))
    return 1 if report["issues"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
