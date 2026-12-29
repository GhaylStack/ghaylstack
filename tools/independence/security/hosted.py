"""Validate saved public workflow summaries without network access or credentials."""
import re
from records import COUNTERS, counters, decode, digest, full_sha, require, uint, unique

JOBS = {"Docker / Integration.Tests", "Docker / Integration.Middleware.Tests"}
STAGES = {"baseline", "after backup", "restored before upgrade", "upgraded", "second apply",
          "candidate recovery", "rollback before old binary", "rollback after old binary"}
CHECKSUMS = {"external_sha256", "metadata_sha256", "rows_sha256"}
METRICS = {"keys", "objects", "rows", "tables", "identity.UserRoles", "identity.Users", "identity.RoleClaims",
           "identity.Roles", "audit.AuditRecords", "files.FileAssets", "public.__EFMigrationsHistory",
           "tenant.Tenants", "webhooks.Subscriptions"}


def acceptance(job):
    lines = job["checks"]
    require(isinstance(lines, list))
    raw, = [s.partition("Acceptance counters ")[2] for s in lines if "Acceptance counters " in s]
    counts = counters(decode(raw))
    summaries = [s for s in lines if "Total:" in s and "Failed:" in s]
    line, = summaries
    require(job["name"].split(" / ")[1] + ".dll" in line)
    values, = re.findall(r"Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)", line)
    skipped = counts["total"] - counts["executed"]
    require(tuple(map(int, values)) == (counts["failed"], counts["passed"], skipped, counts["total"]))
    return {"passed": counts["passed"], "failed": counts["failed"], "total": counts["total"], "skipped": skipped,
            "complete": counts["passed"] == counts["total"] and not job.get("failures")
            and not any(counts[k] for k in COUNTERS - {"passed", "executed", "total"})}


def rehearsal(job):
    comparison = job["comparison"]
    require(set(comparison) == STAGES)
    original = comparison["baseline"]
    for row in comparison.values():
        require(set(row) == CHECKSUMS | METRICS)
        require(all(uint(row[k]) > 0 for k in METRICS))
        require(all(re.fullmatch("[a-f0-9]{64}", row[k]) for k in CHECKSUMS))
    return {"stages": len(comparison), "keys": original["keys"], "rows": original["rows"],
            "objects": original["objects"], "complete": all(row == original for row in comparison.values())}


def workflow(raw, subject, run, scope):
    data = decode(raw)
    require(full_sha(subject) and data["subject"] == subject and full_sha(data["driver"]))
    require(data["scope"] == scope and uint(run) > 0 and uint(data["run"]) == run)
    require(data["url"] == "https://github.com/GhaylStack/ghaylstack/actions/runs/" + str(run))
    require(scope in ("containers", "rehearsal") and isinstance(data["jobs"], list))
    jobs = unique([(job["name"], job) for job in data["jobs"]])
    require(set(jobs) == (JOBS if scope == "containers" else {"rehearsal"}))
    require(len({uint(job["id"]) for job in jobs.values()}) == len(jobs))
    results = {}
    for name, job in jobs.items():
        steps = unique(job["steps"])
        required = ({"Check out the independently pinned test subject", "Run against disposable test containers",
                     "Record counters and check that nothing was silently skipped"} if scope == "containers"
                    else {"Check out the untouched baseline", "Check out the reviewed candidate",
                          "Restore copies, upgrade twice and recover the original state"})
        require(required <= steps.keys())
        statuses = all(state == "success" or (state == "skipped" and name == "Docker / Integration.Middleware.Tests"
                                             and action == "Prepare the browser and its sandbox")
                       for action, state in steps.items())
        result = acceptance(job) if scope == "containers" else rehearsal(job)
        result["complete"] = result["complete"] and statuses and job["conclusion"] == "success"
        results[name] = result
    return {"run": run, "driver": data["driver"], "sha256": digest(raw), "jobs": results,
            "complete": all(r["complete"] for r in results.values())}
