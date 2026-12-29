"""Replay the independent probes and compare reviewed local captures."""

import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess
import sys

import sources


HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
PROJECT = HERE / "ContractProbe.csproj"
DLL = HERE / "bin/Release/net11.0/ContractProbe.dll"
PROFILES = ("routes", "clients", "sources", "behavior")
CLIENT_DETAIL = ("screenSources", "navigationPaths", "unresolvedCalls", "excludedCalls")
CLIENT_LINKS = ("delegatedCalls",)
INPUTS = ("src", "clients", ".template.config", "templates", "global.json")


def save(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def fingerprint(path):
    return sha256(path.read_bytes()).hexdigest()


def schema(snapshot):
    actual, sources_ = snapshot["routes"], snapshot["sources"]
    expected = sorted(module["name"] for module in actual["modules"])
    if not expected or expected != sources_["apiModules"] or expected != sources_["migratorModules"]:
        raise ValueError("Module declarations and API/DbMigrator registrations differ")
    if not actual["routes"] or not actual["handlers"] or not actual["contracts"] or not sources_["testDeclarations"]:
        raise ValueError("Empty backend or test inventory")
    if not sources_["hostRoutes"] or not sources_["strictParsing"] or not sources_["cli"]:
        raise ValueError("Incomplete host or CLI contracts")
    for app in ("mobile", "admin", "dashboard"):
        if not any(screen["app"] == app for screen in snapshot["clients"]["screens"]):
            raise ValueError(f"No screen declarations for {app}")
    clients = snapshot["clients"]
    # Older captures predate source links and separate unknown calls.
    # If any expanded field exists, require the entire expanded schema.
    if any(field in clients for field in CLIENT_DETAIL):
        if any(not isinstance(clients.get(field), list) for field in CLIENT_DETAIL):
            raise ValueError("Incomplete client detail inventory")
        def screen_keys(rows):
            return Counter((r["app"], r["path"], bool(r.get("index"))) for r in rows)
        if screen_keys(clients["screens"]) != screen_keys(clients["screenSources"]):
            raise ValueError("Client screen evidence mismatch")
        if any(c["method"] == "dynamic" or c["path"] == "unresolved" for c in clients["calls"]):
            raise ValueError("Unknown call included in resolved client references")
        if any(c["method"] != "dynamic" and c["path"] != "unresolved" for c in clients["unresolvedCalls"]):
            raise ValueError("Resolved client reference included in unknown calls")
    if "delegatedCalls" in clients:
        if not isinstance(clients["delegatedCalls"], list) or not all(k in clients for k in CLIENT_DETAIL):
            raise ValueError("Incomplete delegated call evidence")
        transports = {(c["app"], c["file"], c["method"], c["path"]) for c in clients["calls"]}
        for link in clients["delegatedCalls"]:
            key = link["app"], link["target"], link["method"], link["path"]
            if key not in transports or link["target"] == link["file"] or not link["member"]:
                raise ValueError("Delegated call missing a matching direct reference")
    if not snapshot["behavior"] or any(type(check.get("passed")) is not bool for check in snapshot["behavior"]):
        raise ValueError("Missing or invalid behavior evidence")
    if len({check["id"] for check in snapshot["behavior"]}) != len(snapshot["behavior"]):
        raise ValueError("Duplicate behavior IDs")
    declarations = Counter(row["owner"] for row in actual["routes"] if row["owner"] != "Platform")
    if declarations != Counter(sources_["declarationCounts"]):
        raise ValueError(f"Investigate source versus runtime module route totals: {declarations}")
    for route in actual["routes"]:
        path = "/" + route["path"].lstrip("/")
        allow = route["allowAnonymous"] or path.startswith(("/scalar/", "/openapi/"))
        if route["anonymousProbe"] != ("continued" if allow else "blocked-401"):
            raise ValueError(f"Unexpected anonymous authorization outcome for {path}")
        if route["permissionSets"] and (allow or any(not group for group in route["permissionSets"])):
            raise ValueError(f"Review contradictory or empty permission requirements for {path}")


def run_capture(args):
    root = args.subject.resolve()
    out = args.out.resolve()
    if out.exists() and any(out.iterdir()):
        raise ValueError("Use an empty output directory to avoid stale evidence")
    out.mkdir(parents=True, exist_ok=True)
    head = sources.git(root, "rev-parse", "HEAD")
    if sources.git(root, "status", "--porcelain", "--", *INPUTS):
        raise ValueError("Commit or isolate changes to the product under test first")
    properties = ["-m:1", "-p:SubjectRoot=" + str(root)]
    restore = ["dotnet", "restore", str(PROJECT), *properties]
    build = ["dotnet", "build", str(PROJECT), "-c", "Release", "-warnaserror", "--no-restore", *properties]
    if args.cache:
        restore.extend(["--source", str(args.cache.resolve())])
    if args.prebuilt:
        restore.append("--no-dependencies")
        build.append("--no-dependencies")
    if args.disable_build_servers:
        restore.append("--disable-build-servers")
        build.append("--disable-build-servers")
    for command in (restore, build):
        subprocess.run(command, cwd=root, check=True)

    # A --prebuilt run is diagnostic only. Require byte-identical product assemblies
    # between the indicated API output and the actual probe runtime directory.
    api = root / "src/Host/GhaylStack.Api/bin/Release/net11.0"
    products = {path.name: fingerprint(path) for path in sorted(api.glob("GhaylStack.*.dll"))}
    if not products or "GhaylStack.Api.dll" not in products:
        raise ValueError("No API assemblies")
    for name, digest in products.items():
        if fingerprint(DLL.parent / name) != digest:
            raise ValueError(f"Stale assembly copied into probe directory: {name}")

    behavior = subprocess.run(["dotnet", str(DLL), "behavior", str(out / "behavior.json")], cwd=root)
    if behavior.returncode not in (0, 1):
        raise ValueError("Behavior runner failed before completing the checks")
    subprocess.run(["dotnet", str(DLL), "routes", str(out / "routes.json")], cwd=root, check=True)
    clients = ["node", str(HERE / "clients.cjs"), str(root), str(out / "clients.json")]
    if args.admin_deps:
        clients.append(str(args.admin_deps.resolve()))
    subprocess.run(clients, cwd=root, check=True)
    save(out / "sources.json", sources.capture(root))
    snapshot = {name: load(out / f"{name}.json") for name in PROFILES}
    schema(snapshot)
    if behavior.returncode != int(any(not check["passed"] for check in snapshot["behavior"])):
        raise ValueError("Inconsistent behavior result")
    if head != sources.git(root, "rev-parse", "HEAD") or sources.git(root, "status", "--porcelain", "--", *INPUTS):
        raise ValueError("Product changed during capture")
    manifest = {
        "schema": 1,
        "commit": head,
        "prebuilt": args.prebuilt,
        "probe": fingerprint(DLL),
        "toolSources": {path.name: fingerprint(path) for path in sorted(HERE.iterdir())
                        if path.is_file() and path.suffix in (".cs", ".csproj", ".props", ".py", ".cjs")},
        "assemblies": products,
        "files": {name: fingerprint(out / f"{name}.json") for name in PROFILES},
    }
    save(out / "manifest.json", manifest)
    print(f"{head} | {len(snapshot['routes']['routes'])} route endpoints | "
          f"{len(snapshot['clients']['screens'])} screen entries | "
          f"{sum(not row['passed'] for row in snapshot['behavior'])} failed checks")
    return behavior.returncode


def read_capture(directory):
    manifest = load(directory / "manifest.json")
    if manifest.get("schema") != 1 or not re.fullmatch("[a-f0-9]{40}", manifest["commit"]):
        raise ValueError("Unrecognized capture")
    data = {}
    for name in PROFILES:
        path = directory / f"{name}.json"
        if manifest["files"][name] != fingerprint(path):
            raise ValueError(f"Digest mismatch: {name}")
        data[name] = load(path)
    schema(data)
    return manifest, data


def signature(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), sort_keys=True)


def comparison(old, new):
    before = {test["id"]: test for test in old["behavior"]}
    after = {test["id"]: test for test in new["behavior"]}
    changed = {
        "failed": sorted(name for name, test in after.items() if not test["passed"]),
        "removedChecks": sorted(before.keys() - after.keys()),
        "fixed": sorted(name for name, test in before.items() if not test["passed"] and after.get(name, {}).get("passed")),
        "contracts": {},
    }
    for profile, fields in (
        ("routes", ("modules", "routes", "handlers", "contracts")),
        ("clients", ("screens", "mobileFiles", "mobilePermissions", "calls", "catalogs", *CLIENT_DETAIL, *CLIENT_LINKS)),
        ("sources", ("apiModules", "migratorModules", "hostRoutes", "cli", "template", "strictParsing")),
    ):
        for name in fields:
            if profile == "clients" and name in (*CLIENT_DETAIL, *CLIENT_LINKS):
                if name not in old[profile] and name not in new[profile]:
                    continue
                if name not in old[profile] or name not in new[profile]:
                    raise ValueError("Replay both revisions with the same client detail schema")
            left, right = old[profile][name], new[profile][name]
            if isinstance(left, list):
                left_counts = Counter(map(signature, left))
                right_counts = Counter(map(signature, right))
                removed = [json.loads(value) for value in sorted((left_counts - right_counts).elements())]
                added = [json.loads(value) for value in sorted((right_counts - left_counts).elements())]
            else:
                removed, added = ([left], [right]) if left != right else ([], [])
            if removed or added:
                changed["contracts"][profile + "." + name] = {"removedOrChanged": removed, "addedOrChanged": added}
    return changed


def run_compare(args):
    baseline, old = read_capture(args.before)
    candidate, new = read_capture(args.after)
    if baseline["toolSources"] != candidate["toolSources"]:
        raise ValueError("Replay both revisions with one reviewed version of the probe")
    if baseline["commit"] == candidate["commit"]:
        raise ValueError("The candidate must differ from the baseline revision")
    if args.expected_before != baseline["commit"] or args.expected_after != candidate["commit"]:
        raise ValueError("Supplied evidence does not match the requested commit pair")
    changes = comparison(old, new)
    report = {"before": baseline["commit"], "after": candidate["commit"], **changes}
    save(args.report, report)
    print(f"{len(changes['failed'])} failed, {len(changes['fixed'])} repaired, "
          f"{len(changes['removedChecks'])} missing checks, {len(changes['contracts'])} changed contract groups")
    return int(bool(changes["failed"] or changes["removedChecks"] or changes["contracts"]))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(required=True)
    capture = commands.add_parser("capture", help="Use an empty evidence directory")
    capture.add_argument("--subject", type=Path, default=REPO)
    capture.add_argument("--out", type=Path, required=True)
    capture.add_argument("--admin-deps", type=Path, help="Admin directory with matching npm ci installation")
    capture.add_argument("--cache", type=Path, help="Optional offline NuGet package source")
    capture.add_argument("--prebuilt", action="store_true", help="Diagnostic run against an already built Release API")
    capture.add_argument("--disable-build-servers", action="store_true")
    capture.set_defaults(run=run_capture)
    compare = commands.add_parser("compare", help="Flag behavioral failures and exact contract deltas for review")
    compare.add_argument("--before", type=Path, required=True)
    compare.add_argument("--after", type=Path, required=True)
    compare.add_argument("--expected-before", required=True)
    compare.add_argument("--expected-after", required=True)
    compare.add_argument("--report", type=Path, required=True)
    compare.set_defaults(run=run_compare)
    args = parser.parse_args()
    return args.run(args)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError, TypeError, subprocess.CalledProcessError) as error:
        print(f"Incomplete contract evidence: {error}", file=sys.stderr)
        sys.exit(2)
