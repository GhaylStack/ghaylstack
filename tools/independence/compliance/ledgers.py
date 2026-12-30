"""Compare tracked license snapshots with independently collected observations."""
from __future__ import annotations

from collections import Counter
import csv
import io
import re

from model import Report, cell, check, safe_relative, table

HISTORY = {
    "npm": "app package version license lock_path direct dev_only".split(),
    "nuget": "package version declaration license license_url source bundled_evidence relationship projects".split(),
}
COLUMNS = {
    "npm": [*HISTORY["npm"], "flags", "integrity"],
    "nuget": ("package version declaration license_or_path nuspec_sha256 license_sha256 "
              "hash_comparison relationship projects").split(),
}
CURRENT = {kind: f"licenses/current/{kind}-licenses.csv" for kind in COLUMNS}


def has_current(report):
    # Presence of either path activates the pair, even if empty or invalid.
    return any(path in report.t.files for path in CURRENT.values())


def identity(kind, row):
    if kind == "npm":
        return row["app"], row["package"], row["version"], row["lock_path"]
    return "src", row["package"].lower(), row["version"].lower(), ""


def read_rows(report, kind, path, raw, role):
    """Require an exact header and unambiguous instances. Never silently pick the last duplicate."""
    columns = HISTORY[kind] if role == "historical-ledger" else COLUMNS[kind]
    records, seen = {}, set()
    if raw is None:
        report.gap("missing-" + role, path)
        return records
    try:
        reader = csv.reader(io.StringIO(raw.decode("utf-8-sig"), newline=""), strict=True)
        if next(reader, None) != columns:
            report.gap("malformed-" + role, path, "header")
            return records
        for fields in reader:
            if len(fields) != len(columns) or any(not value.isprintable() for value in fields):
                report.gap("malformed-" + role, path, reader.line_num)
                continue
            row = dict(zip(columns, fields))
            key = identity(kind, row)
            if not all(value.strip() for value in (key if kind == "npm" else key[1:3])):
                report.gap("malformed-" + role, path, reader.line_num)
                continue
            for value in key:
                cell(value)
            # An npm lock location can contain only one package, regardless of name or version.
            unique = (key[0], key[3]) if kind == "npm" else key
            if unique in seen:
                report.gap("duplicate-" + role + "-entry", path, reader.line_num)
                continue
            seen.add(unique)
            records[key] = row
    except (csv.Error, ValueError):
        report.gap("malformed-" + role, path, "encoding, quoting or unsafe field")
    if not records:
        report.gap("empty-" + role, path)
    return records


def historical_records(report, kind):
    path = f"licenses/{kind}-licenses.csv"
    if not has_current(report):
        return report.t.records(path)
    rows = read_rows(report, kind, path, report.t.files.get(path), "historical-ledger")
    for key, row in rows.items():
        required = ("declaration", "relationship", "projects") if kind == "nuget" else ("direct", "dev_only")
        if not all(row[field].strip() for field in ("license", *required)):
            report.gap("incomplete-historical-ledger", path, " ".join(key).strip())
    return list(rows.values())


def nuget_observations(report, observed):
    details = {}
    for name, version, *metadata in report.rows["metadata"]:
        key = name.lower(), version
        if key in observed and key in details and details[key] != metadata and has_current(report):
            report.gap("conflicting-nuget-metadata", name, version)
        details[key] = metadata
    rows = [(min(names), key[1], *details[key], ",".join(sorted(relations)), ",".join(sorted(projects)))
            for key, (names, relations, projects) in observed.items()]
    report.extra["nuget-observed.csv"] = table(COLUMNS["nuget"], rows)


def complete_metadata(kind, row):
    """Equal CSVs can reproduce the same incomplete or unverified metadata."""
    value = row["license" if kind == "npm" else "license_or_path"]
    if value.strip().upper() in {"", "UNKNOWN", "NOASSERTION", "UNVERIFIED"}:
        return False
    if kind == "npm":
        return bool(row["integrity"])
    if row["hash_comparison"] != "matches-contentHash" or not re.fullmatch("[0-9a-f]{64}", row["nuspec_sha256"]):
        return False
    if row["declaration"] == "file":
        return safe_relative(value) and bool(re.fullmatch("[0-9a-f]{64}", row["license_sha256"]))
    return row["declaration"] == "expression" and not row["license_sha256"]


def diff_counts(rows):
    return dict(Counter(row[0] + "/" + row[1] for row in rows))


def compare_current(report):
    """Keep historical drift under its original columns, and compare every field of the optional pair."""
    if not has_current(report):
        return None
    historical = report.rows["ledger-diff"]
    report.extra["historical-ledger-diff.csv"] = table(report.COLUMNS["ledger-diff"].split(), historical)
    report.rows["ledger-diff"] = []
    for kind, path in CURRENT.items():
        source = kind + "-observed.csv"
        observed = read_rows(report, kind, source, report.extra.get(source), "observation")
        current = read_rows(report, kind, path, report.t.files.get(path), "current-ledger")
        report.counts[kind + "CurrentLedgerEntries"] = len(current)
        for key, row in observed.items():
            if not complete_metadata(kind, row):
                report.gap("incomplete-ledger-metadata", source, " ".join(key).strip())
            if key not in current:
                report.add("ledger-diff", kind, "absent-from-ledger", *key)
                continue
            for column in COLUMNS[kind]:
                if current[key][column] != row[column]:
                    report.add("ledger-diff", kind, column + "-differs", *key)
        for key in current.keys() - observed.keys():
            report.add("ledger-diff", kind, "outside-observed-graph", *key)
    # Provenance, package inspection and graph finalization can still add gaps.
    report.checks["currentLedgers"] = {"differences": len(report.rows["ledger-diff"])}
    return diff_counts(historical)


def verify_ledger_summary(files, tracked, coverage):
    """Bind the reported comparison mode and both diff counts to the exported evidence."""
    active = any(path in tracked for path in CURRENT.values())
    check(all(flag == active for flag in ("historical-ledger-diff.csv" in files,
                                          "historicalLedgerDiff" in coverage,
                                          "currentLedgers" in coverage["checks"])), "incorrect ledger mode")
    expected = {"ledger-diff.csv": coverage["ledgerDiff"]}
    if active:
        expected["historical-ledger-diff.csv"] = coverage["historicalLedgerDiff"]
        current = coverage["checks"]["currentLedgers"]
        check(current["differences"] == sum(coverage["ledgerDiff"].values()), "incorrect current ledger count")
        check(type(current.get("collectionGaps")) is int and
              current["collectionGaps"] == coverage["tables"]["gaps"], "invalid ledger gap count")
    columns = Report.COLUMNS["ledger-diff"].split()
    for path, counts in expected.items():
        reader = csv.reader(io.StringIO(files[path].decode()), strict=True)
        check(next(reader, None) == columns, "incorrect ledger columns")
        rows = list(reader)
        check(all(len(row) == len(columns) for row in rows) and diff_counts(rows) == counts,
              "incorrect ledger diff coverage")
