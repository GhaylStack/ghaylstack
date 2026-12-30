"""Public test receipts and source line numbers. Keep raw test data on the runner."""
from collections import Counter, defaultdict
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from uuid import UUID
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


def source_inventory(tree, changes):
    """Bind all product paths to Git objects from the tested tree, independent of the index."""
    tracked = {}
    for record in tree.split("\0"):
        if record:
            meta, path = record.split("\t", 1)
            _, kind, oid = meta.split()
            if kind == "blob":
                tracked[path] = oid
    products = {p: oid for p, oid in tracked.items() if p.endswith(".cs") and
                not p.startswith(("src/Tests/", "src/ThirdParty/", "src/Host/GhaylStack.Migrations."))}
    return tracked, products, products.keys() & set(changes.split("\0"))


def emit_sources(products, changed, merged):
    """Emit a reversible partition and keep the prior changed-file cohort reproducible."""
    groups = defaultdict(Counter)
    for path, blob in sorted(products.items()):
        states = merged.get(path, {})
        covered = [n for n, hit in states.items() if hit]
        missed = [n for n, hit in states.items() if not hit]
        group = groups["/".join(path.split("/")[:3])]
        group.update(files=1, lines=len(states), hit=len(covered), unmeasured=int(not states))
        if path in changed:
            group.update(changedProducts=1, changedLines=len(states), changedHit=len(covered),
                         changedUnmeasured=int(not states))
        emit("file", path=path, blob=blob, changed=path in changed, unmeasured=not states,
             lines=len(states), hit=len(covered), measurable=ranges(states),
             covered=ranges(covered), missed=ranges(missed))
    for name, group in sorted(groups.items()):
        emit("scope", group=name, files=group["files"], lines=group["lines"], hit=group["hit"],
             unmeasured=group["unmeasured"], changedProducts=group["changedProducts"],
             changedLines=group["changedLines"], changedHit=group["changedHit"],
             changedUnmeasured=group["changedUnmeasured"])
    return sum(groups.values(), Counter())


def digest_rows(values):
    """Hash sorted UTF-8 rows with a final LF, preserving multiplicity."""
    return sha256("".join(v + "\n" for v in sorted(values)).encode("utf-8")).hexdigest()


def execution(trx, name, code, seen_executions):
    """Reconcile every row with its definition and counters without printing test data."""
    raw = trx.read_bytes()
    parsed = ElementTree.fromstring(raw)
    totals = parsed.findall(".//{*}Counters")
    require(len(totals) == 1, "Invalid TRX counters")
    counts = {key: int(totals[0].attrib[key])
              for key in ("total", "passed", "notExecuted", "failed", "executed")}
    receipt = dict(name=name, code=code, **counts, trx=sha256(raw).hexdigest())
    definitions = {}
    for test in parsed.findall(".//{*}UnitTest"):
        key = UUID(test.attrib["id"])
        method = test.find("{*}TestMethod")
        cls = method.attrib["className"]
        base = method.attrib["name"].split("(", 1)[0]
        require(cls and base and not re.search(r"[\r\n]", cls + base), "Invalid test method")
        identifier = cls + "." + base
        require(definitions.setdefault(key, identifier) == identifier, "Conflicting test definitions")

    cases = parsed.findall(".//{*}UnitTestResult")
    executions = {UUID(r.attrib["executionId"]) for r in cases}
    ids = [UUID(r.attrib["testId"]) for r in cases]
    methods = [definitions[key] for key in ids]
    outcomes = Counter(r.get("outcome") for r in cases)
    passed, failed, skipped = (outcomes[k] for k in ("Passed", "Failed", "NotExecuted"))
    other = len(cases) - passed - failed - skipped
    consistent = (counts["total"] == len(cases) and counts["passed"] == passed
                  and counts["failed"] == failed and counts["executed"] == passed + failed
                  and counts["notExecuted"] == skipped == counts["total"] - counts["executed"]
                  and other == 0)
    required = {}
    if name == "Integration.Tests":
        expected = {
            "operator": ".PostgresOperatorTests.",
            "assetRewrite": ".StorageVisibilityRootTests.MigrationJob_Should_MoveLegacyPublicFiles_InEveryTenant_RewriteTheirUrls_And_BeIdempotent",
        }
        for key, fragment in expected.items():
            required[key] = sum(r.get("outcome") == "Passed" and fragment in method
                                and fragment in r.get("testName", "").split("(", 1)[0]
                                for r, method in zip(cases, methods))
    emit("execution", **receipt, requiredCases=required, rows=len(cases), observed=passed,
         observedFailed=failed, observedNotExecuted=skipped, observedOther=other,
         countersMatch=consistent, executionIds=len(executions), testIds=len(set(ids)),
         methods=len(set(methods)), methodSha256=digest_rows(set(methods)),
         methodRowsSha256=digest_rows(methods), testIdRowsSha256=digest_rows(map(str, ids)))
    valid = code == 0 and 0 < len(cases) == passed
    if required and (required["operator"] < 8 or required["assetRewrite"] < 1):
        emit("incomplete", name=name, cause="Required integration evidence missing")
        valid = False
    if len(executions) != len(cases) or not executions.isdisjoint(seen_executions):
        emit("incomplete", name=name, cause="Duplicate execution ID")
        valid = False
    seen_executions.update(executions)
    if not consistent:
        emit("incomplete", name=name, cause="Inconsistent TRX counters")
        valid = False
    unpassed = [(r.get("outcome"), method) for r, method in zip(cases, methods)
                if r.get("outcome") != "Passed"]
    for outcome, method in unpassed[:25]:
        emit("unpassed", suite=name, case=digest_rows([method]),
             outcome=outcome if outcome in {"Failed", "NotExecuted"} else "Other")
    return receipt, valid


def run():
    env = os.environ
    require(env.get("GITHUB_REPOSITORY") == "GhaylStack/ghaylstack" and
            env.get("GITHUB_REF") == "refs/heads/codex/qa-source-lines" and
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
    tracked, products, changed = source_inventory(
        git("ls-tree", "-rz", subject, "--", "src"),
        git("diff", "-z", "--name-only", "--diff-filter=ACMRT", BASE, subject, "--", "src"))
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
    emit("subject", sha=subject, base=BASE, suites=len(suites), productFiles=len(products),
         changedProducts=len(changed),
         settingsSha256=sha256((out / "proof.runsettings").read_bytes()).hexdigest())
    bad = []
    traced = 0
    merged = defaultdict(dict)
    seen_executions = set()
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
            receipt, valid = execution(dest / "data.trx", name, result.returncode, seen_executions)
            if not valid:
                bad.append(name)
            report, digest, copies = one_report(dest)
            # Only publish a suite's data after all its source mappings are checked.
            partial = defaultdict(dict)
            mapped = merge(report, root, tracked, partial)
            for filename, observed_lines in partial.items():
                for line, hit in observed_lines.items():
                    merged[filename][line] = hit or merged[filename].get(line, False)
            traced += mapped
            emit("suite", **receipt, mapped=mapped, coverage=digest, copies=copies)
        except (ValueError, KeyError, AttributeError, FileNotFoundError, ElementTree.ParseError) as err:
            allowed = ("Missing or conflicting coverage reports", "Ambiguous source mapping",
                       "Invalid source coverage", "Invalid TRX counters", "Invalid test method",
                       "Conflicting test definitions")
            reason = str(err) if str(err) in allowed else type(err).__name__
            emit("incomplete", name=name, cause=reason, code=result.returncode,
                 copies=len(list(dest.rglob("coverage.cobertura.xml"))))
            if name not in bad:
                bad.append(name)
    totals = emit_sources(products, changed, merged)
    emit("complete", failed=bad, suites=len(suites), productFiles=len(products),
         changedProducts=len(changed), unmeasured=totals["unmeasured"])
    # A green job certifies complete execution only. Coverage acceptance and
    # uninstrumented paths require the independent release review.
    return int(bool(bad) or not changed or traced < 1 or totals["changedLines"] < 1)


if __name__ == "__main__":
    sys.exit(run())
