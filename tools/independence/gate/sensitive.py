"""Compare the approved executable-line inventory with Git sources and measured hits."""
import hashlib
import re

from records import count, fields, label, passed, record_fields, require, unique_labels
from scan import blobs, category

LOGIC = (".cs", ".csx", ".fs", ".fsx", ".vb", ".razor", ".cshtml", ".js", ".ts", ".tsx",
         ".jsx", ".mjs", ".cjs", ".mts", ".cts", ".py", ".sh", ".ps1", ".psm1", ".sql")

# Indicators only add to the independently reviewed scope. The reviewer must also cover
# wrappers, indirect calls, additional source formats and behavior without these spellings.
INDICATOR = re.compile(
    r"tenant|organizationId|departmentId|scopeGrant|delegat(?:ion|ed)|impersonat|authorization|"
    r"authenticat|permission|isInRole|claimsPrincipal|anonymous|session|accessToken|refreshToken|"
    r"password|secret|credential|apiKey|cookie|dataProtect|encrypt|decrypt|privateKey|"
    r"objectStore|fileStorage|presign|signedUrl|upload|blobStorage|dbContext|queryFilter|"
    r"invoice|billing|payment|balance|quota|audit|webhook|outbox|inbox|backgroundService|hostedService", re.I)
CS_LITERAL = re.compile(
    r'//[^\n]*|/\*.*?\*/|(?P<quotes>"{3,}).*?(?P=quotes)|@"(?:""|[^"])*"|'
    r'"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\\n])*\'', re.S)
CS_CALL = re.compile(
    r"\b(?P<policy>RequirePermission|RequireAuthorization)\s*\("
    r"|\.\s*@?(?P<member>RequirePermission|RequireAuthorization|AuthorizeAsync|HasPermission(?:Async)?|"
    r"IsInRole|IgnoreQueryFilters|Protect|Unprotect|GetPreSignedUrl(?:Async)?)\s*(?:<[^;{}()]+>)?\s*\(")
BODY = re.compile(r"=>|\b(?:return|await|throw|yield)\b|\.\s*\w+\s*\(")


def inspect_source(path, raw):
    encoding = "utf-16" if raw.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig"
    text = raw.decode(encoding).replace("\r\n", "\n").replace("\r", "\n")
    require("\0" not in text, "unreadable source in coverage inventory")
    lines = text.split("\n")
    required = set()
    if path.lower().endswith((".cs", ".csx")):
        # Preserve source lines through comments, verbatim and multiline string literals.
        text = CS_LITERAL.sub(lambda m: " " + "\n" * m[0].count("\n"), text)
        text = re.sub(r"\\u([a-fA-F0-9]{4})", lambda m: chr(int(m[1], 16))
                      if chr(int(m[1], 16)).isalpha() else m[0], text)
        for call in CS_CALL.finditer(text):
            start = call.start("policy" if call["policy"] else "member")
            required.add(1 + text.count("\n", 0, start))
    return lines, bool(required or INDICATOR.search(text)), required, bool(BODY.search(text))


def line_set(values, lines):
    require(isinstance(values, list) and all(count(n) and 0 < n <= len(lines) and lines[n-1].strip()
            for n in values) and values == sorted(set(values)), "invalid executable source lines")
    return set(values)


def reviewed_sources(doc, coverage):
    """Read the exact OIDs already matched to the local Git tree by decision.review."""
    record_fields(coverage, "modules inventory reviewer", "coverage report fields")
    inventory = coverage["inventory"]
    files = doc["files"]
    expected = {p for p in files if category(p) == "operational" and p.lower().endswith(LOGIC)}
    require(coverage["reviewer"] == doc["reviewers"]["30"] and isinstance(inventory, dict)
            and expected <= inventory.keys() <= files.keys(), "incomplete reviewed source inventory")
    tree = {p: (files[p]["mode"], "blob", files[p]["oid"]) for p in inventory}
    sources = {k: {} for k in coverage["modules"]}
    for path, raw in blobs(tree):
        component = files[path]["component"]
        item = inventory[path]
        fields(item, "sha256 lines required rationale", "source inventory fields")
        require(label(item["rationale"]) and item["sha256"] == hashlib.sha256(raw).hexdigest(),
                "missing source scope rationale or mismatched Git bytes")
        lines, sensitive, direct, body = inspect_source(path, raw)
        measured = line_set(item["lines"], lines)
        required = line_set(item["required"], lines)
        require(direct <= required <= measured, "mandatory source line missing from coverage plan")
        require(not sensitive or component in sources, "sensitive source omitted")
        if component in sources:
            require(measured or not body, "executable source has no measured lines")
            if measured:
                sources[component][path] = (measured, required)
        else:
            require(not measured, "unmeasured component with planned executable lines")
    return sources


def approved_suites(summary, checks):
    require(label(summary["tool"]) and label(summary["platform"])
            and isinstance(summary["suites"], dict) and summary["suites"], "coverage collector or suite plan")
    approved = set()
    for check, suites in summary["suites"].items():
        require(check in checks and unique_labels(suites), "invalid coverage suite")
        available = {item["suite"] for item in checks[check]["cases"].values()
                     if item["platform"] == summary["platform"]}
        require(set(suites) <= available, "unverified coverage suite or platform")
        approved.update((check, suite) for suite in suites)
    return approved


def merge_hits(files, expected, inventory, observed):
    require(isinstance(files, dict) and files and files.keys() <= expected.keys(), "unexpected coverage files")
    for path, entry in files.items():
        fields(entry, "oid hits", "coverage file fields")
        hits = entry["hits"]
        require(entry["oid"] == inventory[path]["oid"] and isinstance(hits, list) and hits,
                "wrong coverage source or missing hits")
        previous = 0
        for pair in hits:
            require(isinstance(pair, list) and len(pair) == 2 and all(count(x) for x in pair),
                    "invalid coverage line or hit count")
            line, value = pair
            require(line > previous and line in expected[path][0], "unexpected or duplicate coverage line")
            observed[path][line] = max(observed[path].get(line, 0), value)
            previous = line


def validate_coverage(doc, coverage, checks, load):
    for name, expected in reviewed_sources(doc, coverage).items():
        summary = coverage["modules"][name]
        fields(summary, "lines covered report independent unmeasured tool platform suites", "coverage fields")
        remaining = approved_suites(summary, checks)
        raw = load("lines", name, summary["report"])
        record_fields(raw, "tool platform runs", "line record fields")
        require(raw["platform"] == summary["platform"] and raw["tool"] == summary["tool"]
                and isinstance(raw["runs"], list) and raw["runs"], "line record scope")
        observed = {path: {} for path in expected}
        for run in raw["runs"]:
            fields(run, "check suite run files", "coverage run fields")
            pair = run["check"], run["suite"]
            require(pair in remaining and run["run"] == checks[run["check"]]["run"], "wrong coverage run")
            remaining.remove(pair)
            merge_hits(run["files"], expected, doc["files"], observed)
        require(not remaining, "missing coverage run")
        total = covered = 0
        for path, (lines, required) in expected.items():
            hits = observed[path]
            require(hits.keys() == lines, "unmeasured executable source lines")
            passed(all(hits[n] > 0 for n in required), "required sensitive line not exercised")
            total += len(lines)
            covered += sum(value > 0 for value in hits.values())
        require(total == summary["lines"] and covered == summary["covered"], "coverage summary differs from hits")
        passed(total > 0 and 10 * covered >= 9 * total, "measured sensitive coverage below 90%")
