"""Read selected public evidence as data, without executing a candidate or its tools."""
from __future__ import annotations

from collections import Counter
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import subprocess

BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
IMPORT = "2b90185e8e255a051c1131efc5fde0c5a87ae735"
CONTROL = "231b250b03f6b0f499128fc181f5382b2e0604d5"
REF = "723293c7a1337f7eb968e7f68afb6df7e8dadbf7"
REFERENCES = {REF, "44b952ef9585421c110b01703cd71e9a0f91de02",
              "44412b23675b76fc38ddc8eefba93f60f0127be0", "7d4ba8fb6d86f9c20b6419e6b48ff47f94a9cdb7"}
URL = "https://github.com/GhaylStack/ghaylstack/actions/runs/"


def check(condition, message):
    if not condition:
        raise ValueError(message)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def identifier(s, size=40):
    check(isinstance(s, str) and len(s) == size and re.fullmatch("[0-9a-f]+", s)
          and s != "0" * size, "invalid hash")
    return s


def number(n):
    check(type(n) is int and n >= 0, "invalid count")
    return n


def relative(path):
    check(isinstance(path, str) and path and not path.startswith("/") and
          not any(c in path for c in "\0\\:\r\n") and
          all(p not in ("", ".", "..") for p in path.split("/")), "invalid relative path")
    return path


def index(rows, field):
    result = {}
    for row in rows:
        key = row[field] if isinstance(field, str) else field(row)
        check(key not in result, "duplicate row")
        result[key] = row
    return result


def parse(data):
    def unique(items):
        result = dict(items)
        check(len(result) == len(items), "duplicate JSON key")
        return result

    def refuse(_):
        raise ValueError("non-finite JSON value")
    return json.loads(data, object_pairs_hook=unique, parse_constant=refuse)


def git_id(kind, data):
    # Git's native object format. SHA-256 receipts are stored separately.
    return hashlib.sha1(kind + b" " + str(len(data)).encode() + b"\0" + data).hexdigest()


def root_oid(inventory):
    """Rebuild a Git tree from the complete relative path, mode and object inventory."""
    root = {}
    for path, entry in inventory.items():
        parts = relative(path).split("/")
        parent = root
        for part in parts[:-1]:
            parent = parent.setdefault(part.encode(), {})
            check(isinstance(parent, dict), "path collides with directory")
        key = parts[-1].encode()
        check(key not in parent and entry["mode"] in ("100644", "100755"), "unreviewed file mode")
        parent[key] = (entry["mode"].encode(), identifier(entry["oid"]))

    def encode(folder):
        body = bytearray()
        for name in sorted(folder, key=lambda x: x + (b"/" if isinstance(folder[x], dict) else b"")):
            value = folder[name]
            mode, oid = (b"40000", encode(value)) if isinstance(value, dict) else value
            body.extend(mode + b" " + name + b"\0" + bytes.fromhex(oid))
        return git_id(b"tree", bytes(body))
    check(root, "empty tree")
    return encode(root)


class Reader:
    def __init__(self, root: Path, repo: Path, subject: str):
        self.root = root.resolve(strict=True)
        self.repo = repo
        self.subject = identifier(subject)
        self.receipts = {}
        self.blobs = {}

    def path(self, name):
        path = self.root / relative(name)
        check(path.resolve().is_relative_to(self.root) and path.resolve() == path, "indirect evidence path")
        return path

    def read(self, name):
        data = self.path(name).read_bytes()
        value = digest(data)
        check(self.receipts.setdefault(name, value) == value, "evidence changed within review")
        return data

    def json(self, name):
        return parse(self.read(name))

    def rows(self, name):
        return [parse(line) for line in self.read(name).splitlines()]

    def show(self, sha, path):
        key = identifier(sha) + ":" + relative(path)
        if key not in self.blobs:
            self.blobs[key] = subprocess.run(
                ["git", "-C", str(self.repo), "show", key], check=True, timeout=20,
                capture_output=True).stdout
        return self.blobs[key]


def group(path):
    return "/".join(relative(path).split("/")[:3])


def coverage_rows(files, scopes):
    paths = index(files, "path")
    check(paths, "empty coverage")
    aggregate = {}
    below = []
    for path, item in paths.items():
        hit, total = number(item["hit"]), number(item["lines"])
        check(path.startswith("src/") and path.endswith(".cs") and hit <= total, "invalid file coverage")
        count = last = 0
        for span in item["missed"].split(",") if item["missed"] else ():
            check(re.fullmatch(r"[1-9][0-9]*(-[1-9][0-9]*)?", span), "invalid line range")
            parts = [int(n) for n in span.split("-")]
            check(last < parts[0] <= parts[-1], "overlapping missed lines")
            count += parts[-1] - parts[0] + 1
            last = parts[-1]
        check(total - hit == count, "missed lines disagree")
        key = group(path)
        row = aggregate.setdefault(key, {"group": key, "hit": 0, "lines": 0, "unmeasured": 0})
        row["hit"] += hit
        row["lines"] += total
        row["unmeasured"] += int(total == 0)
        if 10 * hit < 9 * total:
            below.append(item)
    for row in scopes:
        for key in ("hit", "lines", "unmeasured"):
            number(row[key])
    check(aggregate == index(scopes, "group"), "coverage groups disagree")
    return {"changedFiles": len(paths), "hit": sum(x["hit"] for x in scopes),
            "lines": sum(x["lines"] for x in scopes), "scope": aggregate,
            "unmeasured": sorted(p for p, x in paths.items() if not x["lines"]),
            "below90": below, "sensitiveCoverage": None}


def coverage(report, subject, inventory, projects):
    evidence = report["evidence"]
    (head,), (end,) = evidence["subject"], evidence["complete"]
    check(head["sha"] == subject == report["subject"] and head["base"] == BASE, "wrong coverage revision")
    runs, suites = index(evidence["execution"], "name"), index(evidence["suite"], "name")
    check(set(runs) == set(suites) == set(projects) and len(runs) == number(head["suites"])
          == number(end["suites"]) > 0, "incomplete suite set")
    check(len({s["trx"] for s in suites.values()}) == len(suites), "reused TRX digest")
    check(len({s["coverage"] for s in suites.values()}) == len(suites), "reused coverage digest")
    for name, row in suites.items():
        run = runs[name]
        for field in ("code", "executed", "failed", "notExecuted", "passed", "total"):
            check(number(row[field]) == number(run[field]), "suite counters disagree")
        check(identifier(row["trx"], 64) == run["trx"] and identifier(row["coverage"], 64)
              and number(row["mapped"]) > 0 and number(row["copies"]) > 0, "incomplete suite digests")
        check(number(run["observed"]) == run["total"] == run["executed"] + run["notExecuted"]
              and run["executed"] == run["passed"] + run["failed"] and run["total"] > 0,
              "invalid suite counters")
    check(report["conclusion"] == "success" and end["failed"] == [] and
          not any(x["failed"] or x["code"] or x["notExecuted"] for x in runs.values()), "adverse suite status")
    data = coverage_rows(evidence["file"], evidence["scope"])
    if inventory is not None:
        check(all(f["path"] in inventory for f in evidence["file"]), "coverage path outside tree")
    check(data["changedFiles"] == number(head["changedProducts"]) == number(end["productFiles"]),
          "coverage file count mismatch")
    return {**data, "total": sum(row["total"] for row in runs.values()), "suites": suites,
            "settingsSha256": identifier(head["settingsSha256"], 64),
            "treeMembershipChecked": inventory is not None, "rawTrxAndCoverageRehashed": False}


def docker(job):
    lines = job["checks"]
    (raw,) = [x.split("Acceptance counters ", 1)[1] for x in lines if "Acceptance counters " in x]
    (trx,) = [x.split("TRX SHA-256 ", 1)[1] for x in lines if "TRX SHA-256 " in x]
    counters = parse(raw)
    check(set(counters) >= {"total", "executed", "passed", "notExecuted", "failed"} and
          all(re.fullmatch(r"\d+", value) for value in counters.values()), "invalid acceptance totals")
    total = int(counters["total"])
    check(total > 0 and all(int(v) == (total if k in ("passed", "total", "executed") else 0)
                           for k, v in counters.items()), "incomplete docker run")
    return {"passed": total, "trx": identifier(trx, 64), "rawTrxRehashed": False}


def rehearsal(comparison):
    required = {"baseline", "after backup", "restored before upgrade", "upgraded", "second apply",
                "candidate recovery", "rollback before old binary", "rollback after old binary"}
    check(set(comparison) == required, "missing or unknown rehearsal stage")
    baseline = comparison["baseline"]
    for field in ("rows", "tables", "objects", "keys", "identity.Users", "tenant.Tenants",
                  "audit.AuditRecords", "files.FileAssets", "public.__EFMigrationsHistory"):
        check(number(baseline[field]) > 0, "empty fixture")
    for field in ("external_sha256", "metadata_sha256", "rows_sha256"):
        identifier(baseline[field], 64)
    check(all(json.dumps(row, sort_keys=True) == json.dumps(baseline, sort_keys=True)
              for row in comparison.values()), "recovery mismatch")
    return {"matchingStages": sorted(required), "fixture": baseline, "productionProof": False}


def jobs(reader, inventory, projects):
    rows, ids, measurements = [], set(), {}
    for entry in sorted(reader.path("github").glob("*.json")):
        if not re.fullmatch(r"\d+(-coverage|-attempt\d+)?\.json", entry.name):
            continue
        key = "github/" + entry.name
        raw = reader.path(key).read_bytes()
        report = parse(raw)
        if report.get("subject") != reader.subject:
            continue
        reader.receipts[key] = digest(raw)
        run = str(number(report["run"]))
        url = URL + run
        check(re.match(r"^\d+", entry.name)[0] == run, "wrong run identity")
        driver = identifier(report["driver"])
        if "evidence" in report:
            check(report["url"] == url + "/job/" + str(number(report["job"])), "wrong measurement URL")
            jobs_in_run = [{"name": "Linux measurement", "id": report["job"], "conclusion": report["conclusion"]}]
            scope = "coverage"
        else:
            check(report["url"] == url and report["jobs"], "wrong job URL or missing jobs")
            jobs_in_run, scope = report["jobs"], report["scope"]
        for job in jobs_in_run:
            job_id = number(job["id"])
            check(job_id and job_id not in ids, "duplicate job")
            ids.add(job_id)
            row = {"run": run, "job": job_id, "driver": driver, "scope": scope, "name": job["name"],
                   "result": job["conclusion"], "url": url + "/job/" + str(job_id)}
            if row["result"] == "success":
                check(all(status in ("success", "skipped") for _, status in job.get("steps", [])),
                      "job has adverse step")
                if scope == "coverage":
                    measurements[run] = coverage(report, reader.subject, inventory, projects)
                if scope == "containers":
                    row["counters"] = docker(job)
                if scope == "rehearsal":
                    row["recovery"] = rehearsal(job["comparison"])
            else:
                row["failedSteps"] = [name for name, status in job.get("steps", []) if status == "failure"]
                if scope == "compose":
                    events = [parse(x.split(" ", 1)[1]) for x in job["checks"] if ' {"step":' in x]
                    check(any(x["step"] == "source" and x.get("candidate") == reader.subject
                              and x.get("driver") == driver for x in events), "unbound compose proof")
                    row["failedPhases"] = [x["step"] for x in events if x["ok"] is False]
            rows.append(row)
    return {"jobs": rows, "results": dict(Counter(row["result"] for row in rows)),
            "measurements": measurements, "verifiedRemoteAttestation": False}
