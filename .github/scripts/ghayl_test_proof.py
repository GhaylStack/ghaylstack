"""Read-only test replay for the selected public commit. Only counters and digests leave the runner."""
from collections import defaultdict
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from xml.etree import ElementTree

BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
EXPECTED = {"Architecture", "Auditing", "Billing", "Caching", "Catalog", "Chat",
            "Files", "Framework", "Generic", "Identity", "Integration.Middleware",
            "Integration", "Multitenancy", "Notifications", "Organizations",
            "Tickets", "Webhooks", "Workflows"}


def require(value, reason):
    if not value:
        raise ValueError(reason)


def emit(label, **fields):
    print("GHAYL_PROOF", label, json.dumps(fields, sort_keys=True, separators=(",", ":")), flush=True)


def merge(report, root, tracked, lines):
    """Merge by physical product line, never sum overlapping assemblies or test runs."""
    xml = ElementTree.parse(report)
    sources = [Path(x.text) for x in xml.findall(".//sources/source") if x.text]
    if not sources:
        sources = [root]  # absolute or checkout-relative file names
    # Deterministic build roots must still point to an exact tracked file.
    def translate(path):
        if path.root and not path.drive and path.parts[1:2] in {("_",), ("src",)}:
            return root.joinpath(*path.parts[2 if path.parts[1] == "_" else 1:])
        return path
    parsed = 0
    for item in xml.findall(".//class"):
        path = Path(item.attrib["filename"])
        matches = set()
        for source in sources:
            full = translate(source / path).resolve()
            if full.is_relative_to(root):
                relative = full.relative_to(root).as_posix()
                if relative in tracked:
                    matches.add(relative)
        require(len(matches) <= 1, "Ambiguous source mapping")
        if not matches:
            continue
        filename = matches.pop()
        for entry in item.findall("./lines/line"):
            line = int(entry.attrib["number"])
            hits = int(entry.attrib["hits"])
            require(line > 0 and hits >= 0, "Invalid source coverage")
            lines[filename][line] = lines[filename].get(line, False) or hits > 0
            parsed += 1
    return parsed


def one_report(folder):
    # VSTest copies the collector attachment under the TRX run's In/ directory.
    # Count an identical copy once. Distinct reports must never be silently discarded.
    reports = list(folder.rglob("coverage.cobertura.xml"))
    unique = {sha256(p.read_bytes()).hexdigest(): p for p in reports}
    require(len(unique) == 1, "Missing or conflicting coverage reports")
    digest, source = next(iter(unique.items()))
    return source, digest, len(reports)


def ranges(nums):
    out = []
    start = last = None
    for n in sorted(set(nums)):
        if last is None or n > last + 1:
            if start is not None:
                out.append(str(start) if start == last else f"{start}-{last}")
            start = n
        last = n
    if start is not None:
        out.append(str(start) if start == last else f"{start}-{last}")
    return ",".join(out)


def run():
    env = os.environ
    require(env.get("GITHUB_REPOSITORY") == "GhaylStack/ghaylstack" and
            env.get("GITHUB_REF") == "refs/heads/codex/qa-measurements" and
            env.get("RUNNER_ENVIRONMENT") == "github-hosted" and
            env.get("RUNNER_OS") == "Linux" and env.get("GITHUB_EVENT_NAME") == "push",
            "Use the isolated public Linux job")
    root = Path.cwd().resolve()
    subject = env["CANDIDATE_SHA"]
    require(re.fullmatch("[a-f0-9]{40}", subject), "Incomplete revision")
    def git(*args):
        return subprocess.check_output(["git", *args], text=True).strip()
    require(subject == git("rev-parse", "HEAD"), "Subject mismatch")
    require(git("merge-base", subject, BASE) == BASE, "Unexpected base")
    tracked = set(git("ls-files", "-z", "--", "src").split("\0"))
    changed = set(git("diff", "-z", "--name-only", "--diff-filter=ACMRT",
                      BASE, subject, "--", "src").split("\0"))
    focus = sorted(f for f in tracked & changed if f.endswith(".cs") and
                   not f.startswith(("src/Tests/", "src/ThirdParty/", "src/Host/GhaylStack.Migrations.")))
    suites = sorted(Path("src/Tests").glob("*/*.csproj"))
    require({s.stem.removesuffix(".Tests") for s in suites} >= EXPECTED, "Missing required test project")
    require(len({s.stem for s in suites}) == len(suites), "Duplicate test name")
    out = Path(env["RUNNER_TEMP"]) / "proof"
    out.mkdir()
    settings = ElementTree.parse("coverage.runsettings")
    # Include hosted code and async methods in this stricter measurement.
    settings.find(".//Include").text = "[GhaylStack.*]*"
    # The new PostgreSQL operator retains the public assembly name. Excluding it by
    # name hides executable verification code. The historical tree is excluded by path.
    settings.find(".//Exclude").text = "[*.Tests]*"
    settings.find(".//ExcludeByAttribute").text = "GeneratedCodeAttribute"
    settings.find(".//SkipAutoProps").text = "false"
    settings.write(out / "proof.runsettings", encoding="utf-8")
    emit("subject", sha=subject, base=BASE, suites=len(suites), changedProducts=len(focus),
         settingsSha256=sha256((out / "proof.runsettings").read_bytes()).hexdigest())
    bad = []
    traced = 0
    merged = defaultdict(dict)
    for proj in suites:
        name = proj.stem
        require(re.fullmatch("[A-Za-z0-9.]+", name), "Unexpected test assembly name")
        dest = out / name
        command = ["dotnet", "test", str(proj), "--no-build", "-c", "Release",
                   "--blame-hang-timeout", "10min", "--blame-hang-dump-type", "none",
                   "--collect:XPlat Code Coverage", "--settings", str(out / "proof.runsettings"),
                   "--results-directory", str(dest), "--logger", "trx;LogFileName=data.trx"]
        with (out / (name + ".log")).open("wb") as sink:
            result = subprocess.run(command, stdout=sink, stderr=subprocess.STDOUT, timeout=1500)
        try:
            trx = dest / "data.trx"
            parsed = ElementTree.parse(trx)
            totals = parsed.find(".//{*}Counters").attrib
            counts = {key: int(totals.get(key, 0)) for key in ("total", "passed", "notExecuted", "failed", "executed")}
            cases = parsed.findall(".//{*}UnitTestResult")
            observed = sum(r.get("outcome") == "Passed" for r in cases)
            trx_digest = sha256(trx.read_bytes()).hexdigest()
            receipts = {}
            if name == "Integration.Tests":
                expected = {
                    "operator": ".PostgresOperatorTests.",
                    "assetRewrite": ".StorageVisibilityRootTests.MigrationJob_Should_MoveLegacyPublicFiles_InEveryTenant_RewriteTheirUrls_And_BeIdempotent",
                }
                for key, fragment in expected.items():
                    receipts[key] = sum(r.get("outcome") == "Passed"
                                        and fragment in r.get("testName", "").split("(")[0] for r in cases)
            emit("execution", name=name, code=result.returncode, **counts,
                 trx=trx_digest, observed=observed, requiredCases=receipts)
            if name == "Integration.Tests" and (
                    receipts["operator"] < 8 or receipts["assetRewrite"] < 1):
                emit("incomplete", name=name, cause="Required integration evidence missing")
                bad.append(name)
            if (result.returncode or counts["total"] < 1 or counts["total"] != counts["passed"]
                    or counts["total"] != counts["executed"] or counts["total"] != observed):
                if name not in bad:
                    bad.append(name)
                for r in [r for r in cases if r.get("outcome") != "Passed"][:25]:
                    case = r.get("testName", "").split("(")[0]
                    if re.fullmatch("[A-Za-z0-9_.]+", case):
                        emit("unpassed", suite=name, case=case)
            report, digest, copies = one_report(dest)
            # Only publish a suite's data after all its source mappings are checked.
            partial = defaultdict(dict)
            mapped = merge(report, root, tracked, partial)
            for filename, observed_lines in partial.items():
                for line, hit in observed_lines.items():
                    merged[filename][line] = hit or merged[filename].get(line, False)
            traced += mapped
            emit("suite", name=name, code=result.returncode, **counts, mapped=mapped,
                 trx=trx_digest, coverage=digest, copies=copies)
        except (ValueError, KeyError, AttributeError, FileNotFoundError, ElementTree.ParseError) as err:
            allowed = ("Missing or conflicting coverage reports", "Ambiguous source mapping",
                       "Invalid source coverage")
            reason = str(err) if str(err) in allowed else type(err).__name__
            emit("incomplete", name=name, cause=reason, code=result.returncode,
                 copies=len(list(dest.rglob("coverage.cobertura.xml"))))
            if name not in bad:
                bad.append(name)
    groups = defaultdict(lambda: [0, 0, 0])
    for filename in focus:
        states = merged.get(filename, {})
        missed = [n for n in states if not states[n]]
        counts = groups["/".join(filename.split("/")[:3])]
        counts[0] += len(states)
        counts[1] += sum(states.values())
        counts[2] += int(not states)
        emit("file", path=filename, lines=len(states), hit=sum(states.values()), missed=ranges(missed))
    for group, (total, hit, unmeasured) in sorted(groups.items()):
        emit("scope", group=group, lines=total, hit=hit, unmeasured=unmeasured)
    emit("complete", failed=bad, suites=len(suites), productFiles=len(focus))
    # A green job certifies complete execution only. Coverage acceptance and
    # uninstrumented paths require the independent release review.
    return int(bool(bad) or not focus or traced < 1 or not any(group[0] for group in groups.values()))


if __name__ == "__main__":
    sys.exit(run())
