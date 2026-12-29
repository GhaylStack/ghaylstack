"""Offline parsers for public security review. Do not echo external log content."""
from collections import Counter
from hashlib import sha256
import json
import re
from xml.etree import ElementTree as ET


def require(ok):
    if not ok:
        raise ValueError("inconsistent evidence")


def unique(items):
    result = dict(items)
    require(len(items) == len(result))
    return result


def decode(raw):
    return json.loads(raw, object_pairs_hook=unique, parse_constant=lambda _: require(False))


def digest(raw):
    return sha256(raw).hexdigest()


def uint(n):
    require(type(n) is int and n >= 0)
    return n


def full_sha(value):
    return isinstance(value, str) and re.fullmatch("[a-f0-9]{40}", value) and value != "0" * 40


def record(folder, name, subject):
    raw = (folder / (name + ".json")).read_bytes()
    meta = decode(raw)
    log = (folder / (name + ".log")).read_bytes()
    require(full_sha(subject) and meta["commit"] == subject and meta["name"] == name)
    require(log.strip() and digest(log) == meta["logSHA256"])
    require(type(meta["exit"]) is int and meta["timed_out"] is False)
    require(isinstance(meta["command"], list) and all(isinstance(x, str) for x in meta["command"]))
    return meta, log, {"metadataSHA256": digest(raw), "logSHA256": digest(log), "exit": meta["exit"]}


def audit(folder, subject, scope, projects=None):
    meta, log, result = record(folder, scope + "-audit", subject)
    cmd = meta["command"]
    if scope == "nuget":
        require(meta["cwd"] == "." and re.fullmatch(r"src/[A-Za-z0-9.]+\.slnx", cmd[4]))
        require(cmd == ["dotnet", "package", "list", "--project", cmd[4], "--vulnerable",
                        "--include-transitive", "--no-restore", "--format", "json"])
        if projects is not None:
            require(cmd[4] == "src/GhaylStack.slnx")
        result.update(nuget(decode(log), projects))
    else:
        require(cmd in (["npm.cmd", "audit", "--json"], ["npm", "audit", "--json"]))
        require(meta["cwd"] == ("." if scope == "root" else "clients/" + scope))
        result.update(npm(decode(log)))
    return result


def nuget(report, projects=None):
    require(uint(report["version"]) == 1 and report["parameters"].split() == ["--vulnerable", "--include-transitive"])
    require(report["sources"] == ["https://api.nuget.org/v3/index.json"])
    require(set(report) == {"version", "parameters", "sources", "projects"})
    require(isinstance(report["projects"], list) and report["projects"])
    paths = set()
    findings = Counter()
    for project in report["projects"]:
        require(set(project) <= {"path", "frameworks"})
        path = project["path"].replace("\\", "/")
        if not path.startswith("src/") and "/src/" in path:
            path = "src/" + path.split("/src/", 1)[1]
        require(path.startswith("src/") and path.endswith(".csproj") and path not in paths)
        paths.add(path)
        frameworks = project.get("frameworks", [])
        require(isinstance(frameworks, list))
        for framework in frameworks:
            require(set(framework) <= {"framework", "topLevelPackages", "transitivePackages"} and framework["framework"])
            for source in ("topLevelPackages", "transitivePackages"):
                packages = framework.get(source, [])
                require(isinstance(packages, list))
                for package in packages:
                    require(package["id"] and package["resolvedVersion"] and isinstance(package["vulnerabilities"], list))
                    require(package["vulnerabilities"])
                    for item in package["vulnerabilities"]:
                        severity = item["severity"].lower()
                        require(severity in ("critical", "high", "moderate", "low") and item["advisoryurl"])
                        findings[severity] += 1
    if projects is not None:
        require(paths == projects)
    return {"projects": len(paths), "high": findings["high"], "critical": findings["critical"],
            "all": sum(findings.values())}


def npm(report):
    require(uint(report["auditReportVersion"]) == 2 and "error" not in report)
    require(isinstance(report["vulnerabilities"], dict))
    observed = Counter(item["severity"] for item in report["vulnerabilities"].values())
    summary = report["metadata"]["vulnerabilities"]
    levels = {"critical", "high", "moderate", "low", "info"}
    require(set(summary) == levels | {"total"} and set(observed) <= levels)
    require(all(uint(summary[k]) == observed[k] for k in levels))
    require(uint(summary["total"]) == sum(observed.values()))
    dependencies = uint(report["metadata"]["dependencies"]["total"])
    require(dependencies > 0)
    return {"dependencies": dependencies, "high": observed["high"], "critical": observed["critical"],
            "all": summary["total"]}


# Count passing cases only. These are observations, not code coverage percentages.
CLASSES = {
    "Architecture": ("TenantIsolationTests", "AuthorizationMetadataTests"),
    "Identity": ("IdentityTokenBoundaryTests", "IdentityPermissionScopeTests", "PermissionDecisionContractTests",
                 "RoleAuthorizationContractTests", "RefreshTokenCommandHandlerTests"),
    "Multitenancy": ("TenantIsolationRegressionTests", "OperatorScopeIsolationTests", "FinbuckleEventTenantScopeTests"),
    "Caching": ("ScopedAddressTests",),
    "Framework": ("PersistenceTenantBoundaryTests", "SecurityHeadersMiddlewareTests", "DeliveryIsolationTests",
                  "IdempotencyEndpointFilterReplayTests", "StorageAcceptanceTests", "LocalPresignTokenStoreTests"),
    "Files": ("DefaultUploaderOnlyPolicyTests",),
    "Webhooks": ("WebhookSecretProtectorTests", "WebhookPayloadSignerTests", "CreateWebhookSubscriptionSsrfValidatorTests"),
}
COUNTERS = {"total", "executed", "passed", "failed", "error", "timeout", "aborted", "inconclusive",
            "passedButRunAborted", "notRunnable", "notExecuted", "disconnected", "warning",
            "completed", "inProgress", "pending"}


def counters(raw):
    require(set(raw) == COUNTERS and all(re.fullmatch("[0-9]+", v) for v in raw.values()))
    values = {k: int(v) for k, v in raw.items()}
    require(values["total"] > 0 and values["passed"] <= values["executed"] <= values["total"])
    return values


def test_run(folder, subject, name):
    meta, log, result = record(folder, name, subject)
    cmd = meta["command"]
    require(meta["cwd"] == "." and cmd[:6] == ["dotnet", "test", "src/Tests/" + name, "-c", "Release", "--no-build"])
    require("trx;LogFileName=" + name + ".trx" in cmd and not any(x.startswith("--filter") for x in cmd))
    trx = (folder / (name + ".trx")).read_bytes()
    require(b"<!DOCTYPE" not in trx and b"\0" not in trx)
    root = ET.fromstring(trx)
    summary, = root.findall("{*}ResultSummary")
    counts = counters(summary.find("{*}Counters").attrib)
    rows = root.findall("{*}Results/{*}UnitTestResult")
    require(len(rows) == counts["total"] == len({row.attrib["executionId"] for row in rows}))
    outcomes = Counter(row.attrib["outcome"] for row in rows)
    require(outcomes["Passed"] == counts["passed"] and outcomes["Failed"] == counts["failed"])
    require(outcomes["NotExecuted"] == counts["total"] - counts["executed"])
    for k in ("total", "passed", "executed"):
        require(uint(meta["counters"][k]) == counts[k])
    totals, = re.findall(rb"Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)", log)
    require(tuple(map(int, totals)) == (counts["failed"], counts["passed"], outcomes["NotExecuted"], counts["total"]))
    require((name + ".dll").encode() in log)
    classes = Counter(row.attrib["testName"].split("(", 1)[0].split(".")[-2]
                      for row in rows if row.attrib["outcome"] == "Passed")
    passed = {k: classes[k] for k in CLASSES.get(name.removesuffix(".Tests"), ())}
    return {**result, "trxSHA256": digest(trx), "passed": counts["passed"], "total": counts["total"],
            "failed": counts["failed"], "skipped": outcomes["NotExecuted"], "classes": passed,
            "complete": summary.attrib["outcome"] == "Completed" and counts["passed"] == counts["total"]
            and not any(counts[k] for k in COUNTERS - {"passed", "executed", "total"})
            and all(passed.values()) and not meta.get("failed") and meta["exit"] == 0}


# Keep file and line identity when merging suites. Include files with zero hits.
WATCH = {
    "BuildingBlocks/Caching/Extensions.cs",
    "BuildingBlocks/Persistence/TenantIsolationExtensions.cs",
    "BuildingBlocks/Persistence/Inteceptors/AuditableEntitySaveChangesInterceptor.cs",
    "BuildingBlocks/Web/Security/SecurityHeadersMiddleware.cs",
    "BuildingBlocks/Web/Idempotency/IdempotencyEndpointFilter.cs",
    "Modules/Identity/Modules.Identity/Services/MobileSessions.cs",
    "Modules/Identity/Modules.Identity/Authorization/RequiredPermissionAuthorizationHandler.cs",
    "Modules/Identity/Modules.Identity/Authorization/RolePermissionSyncer.cs",
    "Modules/Webhooks/Modules.Webhooks/Services/WebhookSecretProtector.cs",
}


def line_hits(raw, watch):
    require(b"<!DOCTYPE" not in raw and b"\0" not in raw)
    hits = {}
    for item in ET.fromstring(raw).findall("./packages/package/classes/class"):
        path = item.attrib["filename"].replace("\\", "/")
        if path in watch:
            lines = hits.setdefault(path, {})
            for line in item.findall("lines/line"):
                number = int(line.attrib["number"])
                require(number > 0)
                lines[number] = uint(int(line.attrib["hits"])) > 0 or lines.get(number, False)
    return hits


def coverage(folder, subject, runs):
    hits, files = {}, {}
    for suite, result in runs.items():
        if not suite.endswith(".Tests"):
            continue
        _, log, _ = record(folder, suite, subject)
        require(digest(log) == result["logSHA256"])
        ids = re.findall(rb"[/\\]([a-f0-9-]{36})[/\\]coverage\.cobertura\.xml(?:\s|$)", log)
        identifier, = ids
        attachment = (folder / identifier.decode() / "coverage.cobertura.xml").read_bytes()
        files[suite] = digest(attachment)
        for path, lines in line_hits(attachment, WATCH).items():
            merged = hits.setdefault(path, {})
            for number, covered in lines.items():
                merged[number] = covered or merged.get(number, False)
    require(files)
    counts = {p: {"hit": sum(hits[p].values()), "instrumented": len(hits[p])} if p in hits else None
              for p in sorted(WATCH)}
    return {"filesSHA256": files, "lines": counts,
            "complete": all(item and item["hit"] for item in counts.values())}
