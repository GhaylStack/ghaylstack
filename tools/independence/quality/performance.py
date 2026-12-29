"""Recompute paired statistics. Diagnostic only, without retroactive acceptance limits."""
from collections import Counter
import math
from statistics import median

from evidence import BASE, check, identifier, index, number, parse

METRICS = ("p50_us", "p95_us", "p99_us", "ops_s", "alloc_B_op", "live_end_B", "rss_end_B", "process_peak_B")


def close(x, y):
    return type(x) in (int, float) and math.isfinite(x) and math.isclose(x, y, rel_tol=1e-9, abs_tol=1e-9)


def mad(values):
    center = median(values)
    return median(abs(v - center) for v in values)


def recompute(rows, subject, driver, checks):
    data = {kind: [row for row in rows if row["kind"] == kind]
            for kind in ("inputs", "fixture", "trial", "comparison", "complete")}
    check(sum(len(v) for v in data.values()) == len(rows), "unknown performance record")
    (head,), (fixture,), (end,) = data["inputs"], data["fixture"], data["complete"]
    check(head in checks and end in checks and head["candidate"] == subject and head["baseline"] == BASE
          and head["probe_commit"] == driver and identifier(head["probe_sha256"], 64), "unbound performance data")
    count = number(head["pairs"])
    check(count >= 2 and count == number(end["pairs"]) and number(end["metrics"]) == len(METRICS),
          "incomplete performance grid")
    trials = index(data["trial"], lambda x: (x["name"], number(x["pair"]), x["subject"]))
    names = {name for name, _, _ in trials}
    metrics = index(data["comparison"], lambda x: (x["name"], x["metric"]))
    check(len(names) == number(end["workloads"]) > 0 and len(trials) == count * len(names) * 2
          and len(metrics) == len(names) * len(METRICS), "wrong trial count")
    results = {}
    for name in sorted(names):
        pairs = [(trials[name, n, "baseline"], trials[name, n, "candidate"]) for n in range(1, count + 1)]
        check(len({x["batch"] for pair in pairs for x in pair}) == 1, "unequal batch size")
        for n, pair in enumerate(pairs):
            check([x["position"] for x in pair] == ([2, 1] if n % 2 else [1, 2]), "order not alternated")
            for x in pair:
                ops = number(x["operations"])
                check(ops == number(fixture["samples"]) * number(x["batch"]) > 0
                      and 0 < x["p50_us"] <= x["p95_us"] <= x["p99_us"]
                      and number(x["elapsed_ticks"]) > 0 and number(fixture["frequency"]) > 0
                      and close(x["ops_s"], ops * fixture["frequency"] / x["elapsed_ticks"])
                      and close(x["alloc_B_op"], number(x["allocated_bytes"]) / ops), "invalid raw trial")
        results[name] = {}
        for metric in METRICS:
            entry = metrics[name, metric]
            a, b = zip(*((x[metric], y[metric]) for x, y in pairs))
            check(all(type(v) in (int, float) and math.isfinite(v) and v >= 0 for v in a + b),
                  "invalid metric")
            check(all(x or not y for x, y in zip(a, b)), "undefined percentage")
            pct = [100 * (y - x) / x if x else 0 for x, y in zip(a, b)]
            stats = {"baseline": median(a), "candidate": median(b), "baseline_mad": mad(a),
                     "candidate_mad": mad(b), "median_pct": median(pct), "paired_mad_pct": mad(pct),
                     "paired_delta": median(y-x for x, y in zip(a, b))}
            check(all(close(entry[k], v) for k, v in stats.items()) and len(entry["paired_pct"]) == count
                  and all(close(x, y) for x, y in zip(entry["paired_pct"], pct)), "paired comparison mismatch")
            results[name][metric] = round(stats["median_pct"], 5)
    return {"trials": len(trials), "comparisons": len(metrics), "inputs": head, "fixture": fixture,
            "pairedMedianPercent": results, "reportedSignals": dict(Counter(v["signal"] for v in metrics.values())),
            "approvedBudget": None}


def performance(reader, job):
    run = job["run"]
    report = reader.json("github/" + run + ".json")
    (entry,) = [x for x in report["jobs"] if x["id"] == job["job"]]
    checks = [parse(x) for x in entry["checks"] if x.startswith("{")]
    return recompute(reader.rows("github/" + run + "-performance.jsonl"), reader.subject, job["driver"], checks)
