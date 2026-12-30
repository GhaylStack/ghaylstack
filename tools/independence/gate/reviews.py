"""Replay sanitized, subject-bound review details across the remaining release domains."""
import hashlib
import re

from records import checksum, count, digest, fields, label, passed, record_fields, require, unique_labels

SNAPSHOTS = ("records", "files", "permissions", "users", "protectedData", "audit")
AREAS = ("origin", "dependenciesAndLicenses", "behavior", "security", "tenantAndDataIntegrity",
         "verificationAndCoverage", "compatibility", "upgradeAndRecovery", "performance", "deliveryAndOperations")


def review_scope(reports):
    """Plan inputs are selected before results, independent of scan or comparison outcomes."""
    return {
        "targets": {name: item["targets"] for name, item in reports["security"]["scans"].items()},
        "contracts": {name: item["required"] for name, item in reports["compatibility"]["contracts"].items()},
        "snapshots": {name: {key: item[key]["items"] for key in SNAPSHOTS}
                      for name, item in reports["migration"]["checkpoints"].items()},
    }


def validate_origins(doc, reports, load):
    reviewer = doc["reviewers"]["04"]
    record_fields(reports["provenance"], "entries", "provenance report fields")
    for path, entry in reports["provenance"]["entries"].items():
        fields(entry, "oid decision record rationale", "source decision fields")
        row = load("origin", path, entry["record"])
        record_fields(row, "reviewer oid decision comparisons", "source comparison fields")
        details = row["comparisons"]
        require(row["reviewer"] == reviewer and row["oid"] == entry["oid"]
                and row["decision"] == entry["decision"] and isinstance(details, dict)
                and details and details.keys() <= set(doc["references"]) and all(label(v) for v in details.values()),
                "unbound or incomplete source comparison")
    record_fields(reports["repositories"], "inventory", "repository report fields")
    for repo, item in reports["repositories"]["inventory"].items():
        fields(item, "files ledger unverified inherited commit", "repository scope fields")
        if repo == doc["repository"]:
            # The local ledger is already recomputed from the attached provenance entries.
            continue
        row = load("ledger", repo, item["ledger"])
        record_fields(row, "reviewer revision entries", "peer ledger fields")
        entries = row["entries"]
        require(row["reviewer"] == reviewer and row["revision"] == item["commit"]
                and isinstance(entries, dict) and len(entries) == item["files"], "peer ledger mismatch")
        for key, entry in entries.items():
            fields(entry, "decision rationale", "peer source fields")
            require(label(key) and label(entry["rationale"]), "missing peer disposition")
            passed(entry["decision"] in ("original", "licensed-third-party", "generated", "history",
                                         "migration", "attribution"), "unresolved peer source")


def validate_quality(doc, report, load):
    record_fields(report, "reviewer overallTenths modules", "quality report fields")
    for name, assessment in report["modules"].items():
        fields(assessment, "scoreTenths rationale rubric", "quality summary fields")
        row = load("rubric", name, assessment["rubric"])
        record_fields(row, "reviewer scoreTenths findings", "quality rubric fields")
        findings = row["findings"]
        require(row["reviewer"] == doc["reviewers"]["30"] and count(row["scoreTenths"])
                and row["scoreTenths"] == assessment["scoreTenths"] and isinstance(findings, dict)
                and set(findings) == set(AREAS) and all(label(v) for v in findings.values()),
                "incomplete or contradictory quality rubric")


def validate_rights(doc, reports, load):
    sbom = reports["sbom"]
    record_fields(sbom, "bom schemaValidated validation", "SBOM report fields")
    row = load("validation", "sbom", sbom["validation"])
    record_fields(row, "tool specVersion sbom valid errors", "SBOM validation fields")
    identity = checksum(sbom["bom"])
    require(label(row["tool"]) and row["specVersion"] == sbom["bom"]["specVersion"]
            and row["sbom"] == identity, "wrong SBOM validation input")
    passed(row["valid"] is True and row["errors"] == [], "failed SBOM schema validation")
    record_fields(reports["licenses"], "sbom components", "license report fields")
    for name, item in reports["licenses"]["components"].items():
        fields(item, "license compliant noticesPreserved record", "component license fields")
        row = load("rights", name, item["record"])
        record_fields(row, "reviewer sbom license compliant noticesPreserved basis", "license review fields")
        require(row["reviewer"] == doc["reviewers"]["29"] and row["sbom"] == identity
                and row["license"] == item["license"] and label(row["basis"]), "unbound license decision")
        passed(row["compliant"] is True and row["noticesPreserved"] is True, "adverse component license review")


def validate_manifest(report, commit):
    """Match SHA256SUMS.txt to the artifact inventory, preserving the exact publisher bytes."""
    version, text, items = report["version"], report["checksums"], report["items"]
    require(label(version) and digest(report["manifest"]) and isinstance(text, str) and text.isascii()
            and hashlib.sha256(text.encode("ascii")).hexdigest() == report["manifest"],
            "missing or altered checksum manifest")
    if version == "dev-" + commit:
        require({"api", "migrator"} <= items.keys(), "missing development image")
        expected = (items["api"]["sha256"] + "  ghaylstack-api\n"
                    + items["migrator"]["sha256"] + "  ghaylstack-db-migrator\n")
        require(text == expected, "development image checksums differ from approved digests")
        return
    entries = {}
    for line in text.splitlines():
        pair = re.fullmatch(r"([a-fA-F0-9]{64}) [ *]([A-Za-z0-9_.-]+)", line)
        require(pair and pair[2] not in entries, "invalid or duplicate checksum entry")
        entries[pair[2]] = pair[1].lower()
    packages = {name for name in items if name.endswith(".nupkg")}
    if packages:
        require(packages == {"GhaylStack.CLI." + version + ".nupkg",
                             "GhaylStack.NET.StarterKit." + version + ".nupkg"}, "release package inventory")
    require(entries == {name: items[name]["sha256"] for name in packages or items.keys()},
            "checksum list differs from approved artifacts")


def validate_builds(doc, reports, load):
    report = reports["artifacts"]
    record_fields(report, "items version manifest checksums", "artifact report fields")
    validate_manifest(report, doc["commit"])
    for name, item in report["items"].items():
        fields(item, "sha256 size composition origin approved", "artifact fields")
        parts = load("composition", name, item["composition"])
        record_fields(parts, "sha256 size tool sbom components", "composition fields")
        components = parts["components"]
        require(label(parts["tool"]) and parts["sbom"] == reports["licenses"]["sbom"]
                and unique_labels(components) and set(components) <= reports["licenses"]["components"].keys(),
                "unknown or missing artifact components")
        build = load("build", name, item["origin"])
        record_fields(build, "sha256 size version builder id composition inputs", "build fields")
        require(build["version"] == report["version"] and label(build["builder"]) and label(build["id"])
                and build["composition"] == item["composition"] and unique_labels(build["inputs"])
                and set(build["inputs"]) <= doc["files"].keys(), "unbound build inputs")
        for row in (parts, build):
            require(row["sha256"] == item["sha256"] and count(row["size"]) and row["size"] == item["size"],
                    "artifact identity differs from inspection")


def validate_scans(doc, reports, load):
    report = reports["security"]
    record_fields(report, "scans", "security report fields")
    for name, item in report["scans"].items():
        fields(item, "scanned complete critical high record targets", "scan summary fields")
        row = load("scan", name, item["record"])
        record_fields(row, "tool targets", "scan result fields")
        targets = row["targets"]
        require(label(name) and label(row["tool"]) and unique_labels(item["targets"])
                and isinstance(targets, dict) and targets.keys() == set(item["targets"])
                and len(targets) == item["scanned"], "scan targets differ from plan")
        if name in ("direct", "transitive"):
            require(targets.keys() <= reports["licenses"]["components"].keys(), "unknown dependency scan target")
        elif name == "source":
            require(targets.keys() <= doc["files"].keys(), "unknown source scan target")
        elif name == "artifacts":
            require(targets.keys() == reports["artifacts"]["items"].keys(), "incomplete artifact scan")
        for result in targets.values():
            fields(result, "complete findings", "scan target fields")
            require(result["complete"] is True and isinstance(result["findings"], dict), "unfinished scan target")
            for finding, severity in result["findings"].items():
                require(label(finding) and severity in ("critical", "high", "medium", "moderate", "low", "info"),
                        "unknown security finding")
                passed(severity not in ("critical", "high"), "adverse security finding")


def validate_recovery(report, load):
    record_fields(report, "checkpoints", "migration report fields")
    for name, item in report["checkpoints"].items():
        fields(item, "record isolated " + " ".join(SNAPSHOTS), "checkpoint fields")
        row = load("recovery", name, item["record"])
        record_fields(row, "tool isolated snapshots", "recovery record fields")
        require(label(name) and label(row["tool"]) and row["isolated"] is True, "unverified isolated recovery")
        fields(row["snapshots"], " ".join(SNAPSHOTS), "snapshot scope")
        for key, snapshot in row["snapshots"].items():
            fields(snapshot, "before after", "snapshot fields")
            summary = item[key]
            fields(summary, "before after items", "snapshot summary fields")
            for side in ("before", "after"):
                tokens = snapshot[side]
                require(unique_labels(tokens) and len(tokens) == summary["items"]
                        and checksum(sorted(tokens)) == summary[side], "recovery snapshot differs from summary")
            passed(set(snapshot["before"]) == set(snapshot["after"]), "recovery item mismatch")


def validate_contracts(report, load):
    record_fields(report, "contracts", "compatibility report fields")
    for name, item in report["contracts"].items():
        fields(item, "before after regressions compared comparison required", "contract summary fields")
        row = load("comparison", name, item["comparison"])
        record_fields(row, "tool cases", "contract comparison fields")
        cases = row["cases"]
        require(label(name) and label(row["tool"]) and unique_labels(item["required"])
                and isinstance(cases, dict) and cases.keys() == set(item["required"])
                and len(cases) == item["compared"], "contract cases differ from plan")
        for case in cases.values():
            fields(case, "before after result detail", "contract case fields")
            require(all(label(case[k]) for k in ("before", "after", "detail")), "incomplete contract comparison")
            passed(case["result"] == "compatible", "incompatible contract case")
        for side in ("before", "after"):
            require(checksum({key: case[side] for key, case in cases.items()}) == item[side],
                    "contract comparison differs from summary")


def validate_reviews(doc, reports, load):
    validate_origins(doc, reports, load)
    validate_quality(doc, reports["quality"], load)
    validate_rights(doc, reports, load)
    validate_builds(doc, reports, load)
    validate_scans(doc, reports, load)
    validate_recovery(reports["migration"], load)
    validate_contracts(reports["compatibility"], load)
