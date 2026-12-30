"""Cross-check detached, typed review records before any independent decision.

The protected review authority fixes the comparison set, plan, release inputs and
conflicts of interest in advance. Signed records are never their own trust anchor.
"""
import hashlib
import json
import math
import os
import re
from statistics import median

from scan import category

HEX = re.compile(r"[a-f0-9]{64}")
RISK = re.compile(
    r"identity|authoriz|authentica|/auth/|permission|tenan|impersonat|session|password|"
    r"security|cryptogra|protection|persistence|database|storage|webhook|billing|quota|"
    r"realtime|eventing|caching|idempoten|upload|outbox|inbox|/files/|/audit", re.I)
LOGIC = (".cs", ".fs", ".js", ".ts", ".tsx", ".jsx", ".mjs", ".cjs", ".py", ".sh", ".ps1", ".sql")


class Incomplete(ValueError):
    """A required observation or independently approved policy is missing."""


class Failed(ValueError):
    """Observed evidence contradicts a mandatory criterion."""


def require(condition, field):
    if not condition:
        raise Incomplete(field)


def passed(condition, field):
    if not condition:
        raise Failed(field)


def count(n):
    return type(n) is int and n >= 0


def digest(s):
    return isinstance(s, str) and bool(HEX.fullmatch(s)) and s != "0"*64


def label(s):
    return isinstance(s, str) and bool(s.strip()) and s == s.strip() and s.isprintable()


def canonical(value):
    return json.dumps(value, sort_keys=True, allow_nan=False, ensure_ascii=False, separators=(",", ":")).encode()


def checksum(value):
    return hashlib.sha256(canonical(value)).hexdigest()


def strict_json(raw):
    def pairs(values):
        out = {}
        for key, value in values:
            require(key not in out, "duplicate JSON key")
            out[key] = value
        return out

    def refuse(_):
        raise Incomplete("non-finite JSON number")

    def finite(value):
        result = float(value)
        require(math.isfinite(result), "non-finite JSON number")
        return result

    return json.loads(raw, object_pairs_hook=pairs, parse_constant=refuse, parse_float=finite)


def unique_labels(values):
    return isinstance(values, list) and values and all(label(x) for x in values) and len(set(values)) == len(values)


def subject(doc):
    return {k: doc[k] for k in ("repository", "commit", "tree", "baseline")}


def fields(item, names, message):
    require(isinstance(item, dict) and set(item) == set(names.split()), message)


def record_fields(item, names, message):
    fields(item, "repository commit tree baseline schema name " + names, message)


def case_plan(row):
    return checksum({"tool": row["tool"], "cases": {
        name: [case["suite"], case["platform"]] for name, case in row["cases"].items()
    }})


def inventory(doc):
    return {key: {k: entry[k] for k in ("mode", "oid", "component", "author", "contributors", "origin")}
            for key, entry in doc["files"].items()}


def signed_plan(doc, plans, provenance, coverage, performance, releases, dependencies, scope):
    """Calculate the expected commitment. Reviewers compare this with a separately stored plan."""
    return {
        "schema": "ghayl.plan.v3", **subject(doc),
        "repositories": doc["repositories"], "reviewers": doc["reviewers"],
        "references": sorted(doc["references"]), "inventory": checksum(inventory(doc)),
        "localReview": checksum(provenance["entries"]),
        "scope": checksum(scope["inventory"]),
        "cases": plans, "artifacts": checksum(releases["items"]),
        "dependencies": checksum(dependencies["bom"]),
        "sensitive": {k: value["lines"] for k, value in coverage["modules"].items()},
        "budgets": {i: {k: value[k] for k in ("metric", "direction", "limit", "unit", "baseline", "pairs")}
                    for i, value in performance["measurements"].items()},
    }


def validate_provenance(doc, ledger, coverage, quality, scope, h):
    contributors = {name.casefold() for name in doc["reviewers"].values()}
    sensitive = set()
    entries = ledger["entries"]
    require(isinstance(entries, dict) and set(entries) == set(doc["files"]), "file review ledger")
    for path, file in doc["files"].items():
        authors = file["contributors"]
        require(label(file["component"]) and label(file["author"]) and unique_labels(authors)
                and file["author"] in authors, "source contributors")
        require(not contributors.intersection(a.casefold() for a in authors), "author on committee")
        item = entries[path]
        require(file["evidence"] == h and item["oid"] == file["oid"] and item["decision"] == file["origin"]
                and digest(item["record"]) and label(item["rationale"]), "source decision")
        group = category(path)
        if file["origin"] in ("attribution", "migration", "history"):
            require(group == file["origin"] or group == "audit" and file["origin"] == "history",
                    "misclassified exception")
        if group == "operational" and path.lower().endswith(LOGIC) and RISK.search(path):
            sensitive.add(file["component"])
    require(set(quality["modules"]) == set(doc["modules"]) and quality["reviewer"] == doc["reviewers"]["30"],
            "quality reviewer or module scope")
    require(count(quality["overallTenths"]) and quality["overallTenths"] == doc["qualityTenths"],
            "overall quality record")
    measured = coverage["modules"]
    require(isinstance(measured, dict) and measured and sensitive.issubset(measured), "sensitive module omitted")
    require(set(measured) == {k for k, v in doc["modules"].items() if v["sensitive"]}, "sensitive set")
    for name, module in doc["modules"].items():
        evaluation = quality["modules"][name]
        require(count(evaluation["scoreTenths"]) and evaluation["scoreTenths"] == module["qualityTenths"]
                and digest(evaluation["rubric"]) and label(evaluation["rationale"]), "module review record")
        if name in measured:
            item = measured[name]
            require(count(item["lines"]) and count(item["covered"]) and item["lines"] == module["lines"] and
                    item["covered"] == module["covered"] and digest(item["report"]), "coverage denominator")
            require(item["independent"] is True and count(item["unmeasured"]) and item["unmeasured"] == 0,
                    "unmeasured or self-tested logic")
    repositories = scope["inventory"]
    require(isinstance(repositories, dict) and set(repositories) == set(doc["repositories"]), "scope evidence")
    for repo, commit in doc["repositories"].items():
        item = repositories[repo]
        require(item["commit"] == commit and count(item["files"]) and item["files"] > 0 and
                digest(item["ledger"]) and count(item["unverified"]) and count(item["inherited"]), "peer inventory")
        if repo == doc["repository"]:
            require(item["files"] == len(entries) and item["ledger"] == checksum(entries), "local ledger mismatch")
        passed(item["unverified"] == item["inherited"] == 0, "unresolved repository provenance")


def validate_bom(sbom, licenses):
    bom = sbom["bom"]
    require(bom["bomFormat"] == "CycloneDX" and label(bom["specVersion"]) and sbom["schemaValidated"] is True
            and digest(sbom["validation"]), "SBOM type and validation")
    root = bom["metadata"]["component"]["bom-ref"]
    components = bom["components"]
    graph = bom["dependencies"]
    require(label(root) and isinstance(components, list) and components and isinstance(graph, list), "SBOM scope")
    ids = {root}
    for item in components:
        key = item["bom-ref"]
        require(label(key) and key not in ids and label(item["name"]) and label(item["version"]), "SBOM component")
        ids.add(key)
    edges = {}
    for item in graph:
        key, links = item["ref"], item["dependsOn"]
        require(key in ids and key not in edges and isinstance(links, list) and len(set(links)) == len(links)
                and set(links) <= ids, "dependency edges")
        edges[key] = links
    require(set(edges) == ids, "incomplete dependency graph")
    pending, visited = [root], set()
    while pending:
        node = pending.pop()
        if node not in visited:
            visited.add(node)
            pending.extend(edges[node])
    require(ids == visited, "unreachable SBOM instance")
    rights = licenses["components"]
    require(isinstance(rights, dict) and set(rights) == ids and licenses["sbom"] == checksum(bom),
            "license coverage")
    for result in rights.values():
        require(label(result["license"]) and result["license"].upper() not in ("UNKNOWN", "NONE", "NOASSERTION",
                "UNVERIFIED") and digest(result["record"]), "unverified license")
        passed(result["compliant"] is True and result["noticesPreserved"] is True, "license or attribution gap")


def validate_artifacts(report, release):
    items = report["items"]
    require(isinstance(items, dict) and items and all(label(p) for p in items), "missing release assets")
    for item in items.values():
        require(digest(item["sha256"]) and count(item["size"]) and item["size"] > 0 and
                digest(item["composition"]) and digest(item["origin"]), "artifact identity or origin")
        passed(item["approved"] is True, "artifact refused")
    if release is None:
        return
    version = release["version"]
    require(label(version) and report["version"] == version and report["manifest"] == release["sha256"],
            "release metadata")
    dev = version == "dev-" + release["commit"]
    if not dev:
        for name in ("GhaylStack.CLI.", "GhaylStack.NET.StarterKit."):
            require(name + version + ".nupkg" in items, "missing package evidence")
    if dev or release["api"] or release["migrator"]:
        for name in ("api", "migrator"):
            require(name in items and release[name] == "sha256:" + items[name]["sha256"], "unapproved container")


def validate_measurements(report):
    record_fields(report, "measurements", "performance report fields")
    metrics = report["measurements"]
    require(isinstance(metrics, dict) and metrics and all(label(x) for x in metrics), "performance plan")
    dimensions = set()
    for value in metrics.values():
        fields(value, "metric unit direction limit baseline observed pairs record", "metric fields")
        dimension, direction = value["metric"], value["direction"]
        require(label(dimension) and label(value["unit"]) and direction in ("max", "min")
                and digest(value["record"]) and count(value["pairs"]) and value["pairs"] > 0, "metric record")
        require(direction == {"latency": "max", "memory": "max", "throughput": "min"}.get(dimension, direction),
                "wrong performance budget direction")
        dimensions.add(dimension)
        for field in ("baseline", "observed", "limit"):
            v = value[field]
            require(type(v) in (float, int) and 0 <= v < math.inf, "measurement")
        passed(value["observed"] <= value["limit"] if direction == "max" else value["observed"] >= value["limit"],
               "approved performance budget exceeded")
    require({"latency", "throughput", "memory"} <= dimensions, "missing measurement dimension")


def validate_samples(report, load):
    """Use the same paired-trial medians as the independent performance probe."""
    for name, metric in report["measurements"].items():
        row = load("samples", name, metric["record"])
        record_fields(row, "metric unit pairs", "sample record fields")
        pairs = row["pairs"]
        require(row["metric"] == metric["metric"] and row["unit"] == metric["unit"]
                and isinstance(pairs, list) and len(pairs) == metric["pairs"], "paired sample scope")
        for index, pair in enumerate(pairs, 1):
            fields(pair, "index baseline observed", "sample pair fields")
            require(count(pair["index"]) and pair["index"] == index, "missing or repeated sample pair")
            for field in ("baseline", "observed"):
                value = pair[field]
                require(type(value) in (float, int) and 0 <= value < math.inf, "invalid raw measurement")
        observed = median(p["observed"] for p in pairs)
        limit = metric["limit"]
        passed(observed <= limit if metric["direction"] == "max" else observed >= limit,
               "measured performance budget exceeded")
        require(observed == metric["observed"] and median(p["baseline"] for p in pairs) == metric["baseline"],
                "performance summary differs from paired medians")


def validate_exercises(doc, reports):
    security = reports["security"]["scans"]
    require(isinstance(security, dict) and {"direct", "transitive", "source", "artifacts"} <= set(security),
            "security scan coverage")
    for item in security.values():
        require(item["complete"] is True and digest(item["record"]) and count(item["critical"])
                and count(item["high"]) and count(item["scanned"]) and item["scanned"] > 0, "security data")
        passed(item["critical"] == item["high"] == 0, "unresolved security issue")
    recovery = reports["migration"]["checkpoints"]
    require(isinstance(recovery, dict) and {"backup", "restore", "upgrade", "rollback"} <= set(recovery),
            "migration checkpoints")
    for checkpoint in recovery.values():
        require(checkpoint["isolated"] is True and digest(checkpoint["record"]), "isolated rehearsal")
        for kind in ("records", "files", "permissions", "users", "protectedData", "audit"):
            comparison = checkpoint[kind]
            require(digest(comparison["before"]) and digest(comparison["after"]) and count(comparison["items"])
                    and comparison["items"] > 0, "migration evidence")
            passed(comparison["before"] == comparison["after"], "recovery mismatch")
    parity = reports["compatibility"]["contracts"]
    require(isinstance(parity, dict) and {"api", "cli", "clients", "storage", "events"} <= set(parity),
            "contract coverage")
    for entry in parity.values():
        require(digest(entry["before"]) and digest(entry["after"]) and count(entry["regressions"])
                and count(entry["compared"]) and entry["compared"] > 0 and digest(entry["comparison"]),
                "comparison evidence")
        passed(entry["regressions"] == 0, "contract regression")
    record_fields(reports["acceptance"], "outcomes", "acceptance report fields")
    recorded = reports["acceptance"]["outcomes"]
    require(isinstance(recorded, dict) and set(recorded) == set(doc["checks"]), "acceptance scope")
    for k, outcome in recorded.items():
        fields(outcome, "required passed failed skipped receipt", "acceptance fields")
        require(all(count(outcome[field]) for field in ("required", "passed", "failed", "skipped"))
                and outcome["required"] == doc["checks"][k]["executed"]
                and outcome["required"] == outcome["passed"] + outcome["failed"] + outcome["skipped"]
                and outcome["receipt"] == doc["checks"][k]["evidence"], "acceptance reconciliation")
        passed(outcome["failed"] == outcome["skipped"] == 0, "missing passing tests")


def validate_checks(doc, load):
    checks = {}
    for key, measurement in doc["checks"].items():
        fields(measurement, "result executed evidence", "check summary fields")
        row = load("check", key, measurement["evidence"])
        record_fields(row, "tool run cases", "check fields")
        cases = row["cases"]
        require(isinstance(cases, dict) and len(cases) == measurement["executed"]
                and all(label(k) for k in cases) and label(row["tool"]) and digest(row["run"]), "case plan")
        for item in cases.values():
            fields(item, "result suite platform observation", "case fields")
            require(item["result"] in ("pass", "fail", "skip") and digest(item["observation"])
                    and label(item["suite"]) and label(item["platform"]), "case observation")
            passed(item["result"] == "pass", "unsuccessful case")
        checks[key] = row
    return checks


def validate_runs(checks, load):
    executions = set()
    for key, check in checks.items():
        run = load("run", key, check["run"])
        record_fields(run, "id tool suites", "test run fields")
        suites = run["suites"]
        cases = check["cases"]
        require(label(run["id"]) and run["tool"] == check["tool"] and isinstance(suites, dict)
                and set(suites) == {case["suite"] for case in cases.values()}, "test run scope")
        seen = set()
        for suite, report in suites.items():
            fields(report, "platform discovered total executed passed failed skipped filtered", "suite fields")
            names = report["discovered"]
            require(unique_labels(names) and not seen.intersection(names), "duplicate or missing discovered tests")
            for name in names:
                require(name in cases and cases[name]["suite"] == suite
                        and cases[name]["platform"] == report["platform"], "unexpected suite, case or platform")
                case = cases[name]
                row = load("observation", key, case["observation"])
                record_fields(row, "run case suite platform execution result detail", "observation fields")
                require(row["run"] == check["run"] and row["case"] == name and row["suite"] == suite
                        and row["platform"] == case["platform"] and label(row["detail"])
                        and label(row["execution"]), "unbound or empty case observation")
                execution = (run["tool"], run["id"], row["execution"])
                require(execution not in executions, "reused test execution")
                executions.add(execution)
                passed(row["result"] == case["result"] == "pass", "required case did not pass")
            seen.update(names)
            counters = ("total", "executed", "passed", "failed", "skipped", "filtered")
            require(all(count(report[k]) for k in counters), "invalid suite counters")
            passed(report["failed"] == report["skipped"] == report["filtered"] == 0, "incomplete or failed suite")
            require(report["total"] == report["executed"] == report["passed"] == len(names),
                    "suite counters differ from individual outcomes")
        require(seen == set(cases), "missing required case")


def validate(doc, blobs, release):
    consumed = set()

    def load(kind, key, h):
        # decision.review has decoded and hashed every attachment, including the nested records.
        require(digest(h) and h in blobs and blobs[h].strip(), "missing or blank " + kind + " attachment")
        require(h not in consumed, "shared " + kind + " attachment")
        consumed.add(h)
        row = strict_json(blobs[h].decode("utf-8"))
        require(isinstance(row, dict) and row.get("schema") == "ghayl." + kind + ".v2"
                and row.get("name") == key and subject(row) == subject(doc),
                "wrong evidence schema, kind or subject")
        return row

    checks = validate_checks(doc, load)
    plans = {name: case_plan(check) for name, check in checks.items()}
    reports = {key: load("report", key, h) for key, h in doc["reports"].items()}
    validate_provenance(doc, reports["provenance"], reports["coverage"], reports["quality"],
                        reports["repositories"], doc["reports"]["provenance"])
    validate_bom(reports["sbom"], reports["licenses"])
    validate_artifacts(reports["artifacts"], release)
    validate_measurements(reports["performance"])
    validate_exercises(doc, reports)
    policy = signed_plan(doc, plans, reports["provenance"], reports["coverage"], reports["performance"],
                         reports["artifacts"], reports["sbom"], reports["repositories"])
    require(os.getenv("GHAYL_REVIEW_POLICY_SHA256") == checksum(policy),
            "no exact independently approved release plan")
    validate_runs(checks, load)
    validate_samples(reports["performance"], load)
    require(len(consumed) == len(blobs), "unreferenced attachment")
