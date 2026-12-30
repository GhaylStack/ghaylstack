"""Run paired, in-process measurements against two reviewed Git commits."""
import argparse
import hashlib
import io
import json
import math
import os
import platform
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
from statistics import median

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
CANDIDATE = "04f935680ffe548524ad43b73cb23a041b54ee4e"
PATHS = ("global.json", "src/Directory.Packages.props", "src/Directory.Build.props",
         "src/.editorconfig", "src/BuildingBlocks", "src/Modules", "src/ThirdParty")
CASES = {"tenant_status": 1, "user_permissions": 1, "permission_catalog": 1,
         "event_inbox_replay": 1, "cache_hit": 1024, "cache_remove_refill": 128}
METRICS = ("p50_us", "p95_us", "p99_us", "ops_s", "alloc_B_op", "live_end_B", "rss_end_B", "process_peak_B")
LABELS = ("baseline", "candidate")


def emit(kind, **fields):
    print(json.dumps({"kind": kind, **fields}, separators=(",", ":"), allow_nan=False), flush=True)


def order(pair):
    return LABELS if pair % 2 == 0 else LABELS[::-1]


def git(*args):
    return subprocess.check_output(["git", "--no-replace-objects", *args], cwd=ROOT)


def commit(value):
    if not re.fullmatch(r"[0-9a-f]{40}", value):
        raise ValueError("Use a full lower-case commit SHA")
    if git("rev-parse", "--verify", value + "^{commit}").decode().strip() != value:
        raise ValueError("Expected a commit object")
    return value


def export(sha, destination):
    source = git("archive", "--format=tar", commit(sha), *PATHS)
    with tarfile.open(fileobj=io.BytesIO(source), mode="r:") as archive:
        for item in archive:
            if not (item.isfile() or item.isdir()) or "\\" in item.name or ":" in item.name:
                raise ValueError("Unsupported archive entry")
            archive.extract(item, path=destination, filter="data")
    driver = destination / "driver"
    driver.mkdir()
    for file in driver_files():
        shutil.copyfile(file, driver / file.name)


def driver_files():
    return sorted(p for p in (HERE / "driver").iterdir() if p.suffix in (".cs", ".csproj", ".props"))


def scratch_root(parent):
    # Python extraction and cleanup may cross MAX_PATH in a nested Windows checkout.
    # Use a local drive and keep the extended path prefix away from MSBuild and NuGet.
    path = Path(parent or tempfile.gettempdir()).resolve()
    if os.name == "nt":
        if len(path.drive) != 2:
            raise ValueError("Select a local drive for the Windows scratch directory")
        return Path("\\\\?\\" + str(path))
    return path


def environment(scratch):
    # TestServer sees no inherited service endpoints, publishing credentials, hooks or proxy settings.
    names = ("PATH", "SystemRoot", "COMSPEC", "PATHEXT", "ProgramFiles", "ProgramFiles(x86)",
             "ProgramW6432", "DOTNET_ROOT", "LD_LIBRARY_PATH", "LANG", "LC_ALL")
    env = {key: os.environ[key] for key in names if key in os.environ}
    env.update({
        "DOTNET_PROCESSOR_COUNT": "2", "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
        "DOTNET_NOLOGO": "1", "DOTNET_CLI_USE_MSBUILD_SERVER": "0",
        "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE": "true", "MSBUILDDISABLENODEREUSE": "1",
        "UseSharedCompilation": "false", "DOTNET_CLI_HOME": str(scratch),
        "TEMP": str(scratch), "TMP": str(scratch), "TMPDIR": str(scratch),
        "HOME": str(scratch), "USERPROFILE": str(scratch), "LOCALAPPDATA": str(scratch),
        "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false", "APPDATA": str(scratch)
    })
    return env


def build(target, public, revision):
    env = environment(target)
    cache = os.environ.get("NUGET_PACKAGES") or Path.home() / ".nuget" / "packages"
    env["NUGET_PACKAGES"] = str(Path(cache).resolve())
    feed = '<add key="nuget.org" value="https://api.nuget.org/v3/index.json" />' if public else ""
    (target / "probe.config").write_text(
        f"<configuration><packageSources><clear />{feed}</packageSources></configuration>", encoding="utf-8")
    project = "driver/Measure.csproj"
    restore = ["dotnet", "restore", project, "--disable-parallel", "--configfile", "probe.config",
               "-p:NuGetAudit=true", "-p:NuGetAuditMode=all", "-p:NuGetAuditLevel=low", "-warnaserror"]
    adapter = ["-p:ProbeControl=true"] if revision == BASE else []
    for cmd in (restore, ["dotnet", "build", project, "--no-restore", "-c", "Release", *adapter,
                          "-warnaserror", "-m:2", "-v:q"]):
        subprocess.run(cmd, env=env, cwd=target, stdout=sys.stderr, check=True, timeout=900)
    return subprocess.check_output(["dotnet", "--version"], cwd=target, env=env, text=True).strip()


def trial(target, warmup, samples):
    env = environment(target)
    env["DOTNET_TieredCompilation"] = "0"
    proc = subprocess.run(
        ["dotnet", "driver/bin/Release/net11.0/Measure.dll", str(warmup), str(samples)],
        cwd=target, env=env, text=True, capture_output=True, timeout=240)
    if proc.returncode:
        # Never forward application output or stack traces into public logs.
        error = re.search(r"Unhandled exception\. ([\w.]+):", proc.stderr)
        raise RuntimeError("Driver failed: " + (error[1] if error else str(proc.returncode)))
    return validate(json.loads(proc.stdout), warmup, samples)


def validate(result, warmup, samples):
    rows = result.pop("rows")
    if (result["warmup"] != warmup or result["samples"] != samples or result["processors"] != 2 or
            result["frequency"] <= 0 or result["catalog_size"] <= 1 or
            not re.fullmatch(r"[0-9A-F]{64}", result["bodies_sha256"]) or
            [row["name"] for row in rows] != list(CASES)):
        raise ValueError("Unexpected driver configuration or workload set")
    for row in rows:
        batch = CASES[row["name"]]
        count = samples * batch
        if (row["batch"] != batch or row["operations"] != count or
                row["elapsed_ticks"] <= 0 or row["allocated_bytes"] < 0 or
                any(not math.isfinite(row[k]) or row[k] < 0 for k in METRICS) or
                not 0 < row["p50_us"] <= row["p95_us"] <= row["p99_us"] or
                not math.isclose(row["ops_s"], count * result["frequency"] / row["elapsed_ticks"]) or
                not math.isclose(row["alloc_B_op"], row["allocated_bytes"] / count) or
                min(row["live_start_B"], row["rss_start_B"], row["live_end_B"], row["rss_end_B"]) <= 0 or
                row["process_peak_B"] < row["rss_end_B"] or
                len(row["collections"]) != 3 or min(row["collections"]) < 0):
            raise ValueError("Inconsistent measurement: " + row["name"])
    return result, {row["name"]: row for row in rows}


def measure(subjects, pairs, warmup, samples):
    metadata = None
    history = []
    for pair in range(pairs):
        values = {}
        for position, label in enumerate(order(pair)):
            current, rows = trial(subjects[label], warmup, samples)
            if metadata is None:
                metadata = current
                emit("fixture", **metadata)
            elif metadata != current:
                raise ValueError("Runtime, workload or response drift")
            values[label] = rows
            for row in rows.values():
                emit("trial", pair=pair + 1, position=position + 1, subject=label, **row)
        history.append(values)
    return history


def mad(values):
    middle = median(values)
    return median(abs(x - middle) for x in values)


def summarize_metric(metric, baseline, candidate):
    if len(baseline) != len(candidate) or not baseline:
        raise ValueError("Missing pair")
    oriented = -1 if metric == "ops_s" else 1
    # Preserve the sign of candidate-minus-baseline in the numbers even for throughput.
    delta = [b - a for a, b in zip(baseline, candidate)]
    changes = [100 * (b / a - 1) if a else (0 if not b else None)
               for a, b in zip(baseline, candidate)]
    stats = {
        "metric": metric, "baseline": median(baseline), "candidate": median(candidate),
        "baseline_mad": mad(baseline), "candidate_mad": mad(candidate),
        "paired_delta": median(delta), "paired_pct": changes,
        "median_pct": None, "paired_mad_pct": None,
    }
    if None in changes:
        return {**stats, "signal": "unresolved_zero_baseline"}
    center, spread = median(changes), mad(changes)
    stats.update(median_pct=center, paired_mad_pct=spread)
    if metric.endswith("_B"):
        return {**stats, "signal": "process_observation"}
    threshold, minimum = (5.0, 16.0) if metric == "alloc_B_op" else (10.0, 0.0)
    substantial = [abs(p) >= threshold and abs(d) >= minimum for p, d in zip(changes, delta)]
    if len(changes) < 6 or len(changes) % 2:
        signal = "insufficient_pairs"
    elif not any(substantial):
        signal = "within_band"
    elif (all(substantial) and all(p * center > 0 for p in changes)
          and spread <= abs(center) / 2 and
          all(mad(group) <= 0.15 * median(group) for group in (baseline, candidate))):
        signal = "repeatable_regression" if oriented * center > 0 else "repeatable_improvement"
    else:
        signal = "unresolved_noise_or_mixed"
    return {**stats, "signal": signal}


def report(history):
    for case in CASES:
        for metric in METRICS:
            groups = [[pair[label][case][metric] for pair in history] for label in LABELS]
            emit("comparison", name=case, **summarize_metric(metric, *groups))
    emit("complete", pairs=len(history), workloads=len(CASES), metrics=len(METRICS))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", default=BASE)
    parser.add_argument("--candidate", default=CANDIDATE)
    parser.add_argument("--scratch-parent", type=Path, help="Existing parent for an automatically removed temporary directory")
    parser.add_argument("--restore-public", action="store_true", help="Allow unauthenticated NuGet.org restore with audit")
    parser.add_argument("--pairs", type=int, choices=(6, 8, 10, 12), default=6)
    args = parser.parse_args()
    refs = dict(zip(LABELS, [commit(args.baseline), commit(args.candidate)]))
    if refs["baseline"] == refs["candidate"]:
        parser.error("Provide distinct source commits")
    driver = hashlib.sha256()
    for source in [HERE / "compare.py", *driver_files()]:
        driver.update(source.name.encode() + b"\0" + source.read_bytes().replace(b"\r\n", b"\n"))
    with tempfile.TemporaryDirectory(prefix="gp-", dir=scratch_root(args.scratch_parent)) as scratch:
        local = Path(scratch.removeprefix("\\\\?\\")) if os.name == "nt" else Path(scratch)
        subjects = {label: local / label[0] for label in LABELS}
        versions = []
        for label, target in subjects.items():
            export(refs[label], Path(scratch) / target.name)
            versions.append(build(target, args.restore_public, refs[label]))
        if versions[0] != versions[1]:
            raise ValueError("SDK mismatch")
        emit("inputs", **refs, pairs=args.pairs, sdk=versions[0], runner=platform.platform(),
             probe_sha256=driver.hexdigest(), probe_commit=git("rev-parse", "HEAD").decode().strip(),
             restore="public_audited" if args.restore_public else "offline_diagnostic",
             tiered_compilation=False, concurrency=1)
        report(measure(subjects, args.pairs, 256, 1536))


if __name__ == "__main__":
    main()
