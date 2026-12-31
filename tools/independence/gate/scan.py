"""Compare the reviewed Git baseline with a candidate. Do not inspect untracked local data."""
import collections
import hashlib
import json
import re
import subprocess
import unicodedata
from pathlib import Path

BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
MIGRATIONS = "src/Host/GhaylStack.Migrations.PostgreSQL/"
LEGAL = ("LICENSE", "NOTICE", "THIRD-PARTY-NOTICES.md", "src/ThirdParty/Finbuckle/LICENSE")
PATTERN = re.compile(
    r"full[.\s_-]*stack[.\s_-]*hero|hero[.\s_-]*realtime[.\s_-]*extensions"
    r"|(?<![a-z0-9])fsh(?![a-z0-9])|fsh(?:user|role|roleclaim|starter|framework|realtime|module|core|events|signalr|admin|dashboard|web|app)"
    r"|(?<![a-z0-9])f[\W_]+s[\W_]+h(?![a-z0-9])",
    re.IGNORECASE,
)
COMPOUND = re.compile(r"(?<![A-Z])FSH(?=[A-Z_])|(?<![a-z])Fsh(?=[A-Z])|(?<=\w)FSH(?![a-z])")
# Single reviewed negative control. It is not a directory or a wildcard exception.
DETECTOR = ("tools/independence/census/census.py",
            "16e61439f411b1642b5e19133629868eaddb118b0a0cd14975a9b87526c5575c")
# Only these reviewed maintainer bytes may contain the listed detector or fixture lines.
# An edited file, relocated marker or duplicate requires an independent review.
COMPLIANCE_CHECKS = {
    "tools/independence/compliance/model.py": (
        "e63af127f9669ed95aa97c5246833675888b66c2549934b65c1bb6267dc81254", (
            (24, "1b43aa0f14338e49c094c0be523f99d50b063c7c7f21254014c043ebec824f05"),
            (192, "64f85d31e5d33496c448c31086c620545ffbcb0dc32975993c5b6674c4b5ec19"),
        )),
    "tools/independence/compliance/provenance.py": (
        "aff0f07d8f1e30d52adb06a8a11836c311a2e004c2cfed71949875b1ce127bad", (
            (300, "df9724688bde4d11b2e6987444ba54d13e46de61f07f4909f5f661dad50816b5"),
            (302, "3027e2b2394576f4f7aec1437399f740fac6826dc6a4100264fa9fdcab0489dc"),
            (314, "8c13319ea5730442bf6778f5eaa54c0d821f252ccef6ae5fe6ed6e2ffb0ee036"),
        )),
    "tools/independence/compliance/test_compliance.py": (
        "daf74f12b4734579178b730f27f42580eaee2286e60291bfa0779eaf3804de64", (
            (147, "7600440047993f618e8ead399f0c59a3d90b8e0c1e2d5b92372af386a9da53c4"),
            (156, "dd6906cf7f702ff59bd73e92ec5bf69a78ccb9c3fba40791ed011a7903adbc1d"),
            (210, "d5268e945c8d921e34cefe723ccc729e4f3807dcd2ffc3a0ee2f1fb90f1aafb1"),
            (211, "d9c344fa8d2d6d7be45e0b555a7a25d503139622070b6586f86d07de91c2dad1"),
        )),
}
# Existing public extension methods are compatibility debt even if they are still needed in a draft.
EXTENSION = re.compile(r"\b(?:Add|Use|Map|Configure)Hero[A-Z]\w*")
HISTORY = re.compile(r"^(?:CHANGELOG|RELEASE-NOTES-v[0-9][\w.-]*)\.md$")
SELF = {
    "tools/independence/gate/scan.py", "tools/independence/gate/test_gate.py",
}
REPORTS = {"GHAYL-PROVENANCE-AUDIT.md", "GHAYL-FUNCTIONAL-BASELINE.md", "GHAYLSTACK-INDEPENDENCE-CERTIFICATION.md"}


def git(*args, data=None):
    return subprocess.run(["git", *args], input=data, capture_output=True, check=True).stdout


def listing(commit):
    if not re.fullmatch("[0-9a-f]{40}", commit):
        raise ValueError("Expected full Git SHA")
    items = {}
    for line in git("ls-tree", "-rz", commit).split(b"\0"):
        if not line:
            continue
        meta, name = line.split(b"\t", 1)
        mode, kind, oid = meta.decode("ascii").split()
        items[name.decode("utf-8")] = (mode, kind, oid)
    if not items:
        raise ValueError("Empty tree")
    return items


def blobs(tree):
    batch = [(p, meta[2]) for p, meta in tree.items() if meta[1] == "blob"]
    for first in range(0, len(batch), 80):
        window = batch[first:first+80]
        data = git("cat-file", "--batch", data=b"".join(h.encode()+b"\n" for _, h in window))
        offset = 0
        for p, h in window:
            end = data.index(b"\n", offset)
            oid, kind, length = data[offset:end].split()
            if oid.decode() != h or kind != b"blob":
                raise ValueError("Inconsistent Git object stream")
            offset = end + 1 + int(length)
            if data[offset:offset+1] != b"\n":
                raise ValueError("Truncated Git object stream")
            yield p, data[end+1:offset]
            offset += 1
        if offset != len(data):
            raise ValueError("Unexpected extra bytes")


def marker(line):
    # Decode common C#, JSON, HTML and URI escapes before checking the visible spelling.
    line = re.sub(r"\\u([a-fA-F0-9]{4})|\\x([a-fA-F0-9]{2})|%([a-fA-F0-9]{2})",
                  lambda m: chr(int(next(g for g in m.groups() if g), 16)), line)
    if "&#" in line:
        import html
        line = html.unescape(line)
    line = unicodedata.normalize("NFKC", line).translate({8203:None,8204:None,8205:None,65279:None})
    line = re.sub(r"""['"]\s*(?:\+|\.)\s*['"]""", "", line)
    return bool(PATTERN.search(line) or COMPOUND.search(line) or EXTENSION.search(line))


def notice(p):
    return p in LEGAL or p.startswith("licenses/") or "/fonts/licenses/" in p


def category(p):
    if notice(p) and Path(p).suffix.lower() in ("", ".md", ".txt", ".csv", ".json", ".license"):
        return "attribution"
    if p in SELF or p in REPORTS or HISTORY.fullmatch(p) or p == "docs/STATE-COMPATIBILITY.md":
        return "history"
    if p.endswith(".md") and p.startswith(("docs/architecture/adr/", "docs/independence/")):
        return "audit"
    if p.startswith(MIGRATIONS) and re.search(r"/\d{14}_[^/]+\.cs$", p):
        return "migration"
    if p.startswith("src/Tests/") or p.startswith("clients/") and "/tests/" in p:
        return "test"
    if p in (".github/scripts/check-branding.py", ".github/workflows/template-smoke.yml"):
        return "negative-check"
    return "operational"


def matches(path, data):
    if marker(path):
        yield 0, "path"
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        decoded = data.decode("utf-16")
    elif b"\0" in data:
        if Path(path).suffix.lower() in (".cs",".tsx",".ts",".js",".mjs",".json",".tf",".yml",".ps1",".sh",".csproj"):
            raise ValueError("Undecodable source " + path)
        return
    else:
        decoded = data.decode("utf-8-sig", errors="replace")
    if path.endswith(".svg"):
        decoded = re.sub(r"data:image/(?:png|jpeg|webp|gif);base64,[A-Za-z0-9+/=]+", "", decoded)
    for number, line in enumerate(decoded.splitlines(), 1):
        if marker(line):
            yield number, hashlib.sha256(line.strip().encode()).hexdigest()


def compare(base, candidate, history, contents):
    old = collections.Counter()
    notices, old_migrations = {}, {}
    for path, data in history:
        group = category(path)
        if group == "migration":
            old_migrations[path] = base[path]
        if path in LEGAL or notice(path) and path.endswith((".txt", "LICENSE")):
            notices[path] = data.replace(b"\r\n", b"\n").strip()
        if group in ("operational", "test", "negative-check"):
            old.update((path, key) for _, key in matches(path, data))
    problems, debt, ignored = [], [], collections.Counter()
    detector_available = True
    for p, meta in old_migrations.items():
        if candidate.get(p) != meta:
            problems.append({"path":p, "reason":"historical migration changed or missing"})
    for p in notices.keys() - candidate.keys():
        problems.append({"path":p,"reason":"attribution missing"})
    for p, (mode, kind, _) in candidate.items():
        if kind != "blob" or mode == "120000":
            problems.append({"path":p,"reason":"unverified pointer or symbolic link"})
    for path, data in contents:
        group = category(path)
        if path in notices and notices[path] not in data.replace(b"\r\n", b"\n"):
            problems.append({"path":path,"reason":"attribution changed, require separate legal review"})
        if path in old_migrations or group in ("attribution", "history", "audit"):
            ignored[group] += 1
            continue
        if data.startswith(b"version https://git-lfs.github.com/spec/v1"):
            problems.append({"path":path,"reason":"LFS object not verified"})
        reviewed_lines = set()
        if path in COMPLIANCE_CHECKS:
            approved, positions = COMPLIANCE_CHECKS[path]
            if hashlib.sha256(data).hexdigest() == approved and candidate[path][0] == "100644":
                reviewed_lines.update(positions)
        for n, key in matches(path, data):
            if (n, key) in reviewed_lines:
                reviewed_lines.remove((n, key))
                ignored["compliance detector"] += 1
                continue
            if detector_available and (path, key) == DETECTOR:
                detector_available = False
                ignored["census detector"] += 1
                continue
            loc = {"path":path, "line":n, "fingerprint":key}
            if old[path,key] > 0:
                old[path,key] -= 1
                if group == "operational":
                    debt.append(loc)
                else:
                    ignored[group] += 1
            else:
                problems.append({**loc, "reason":"new legacy identity"})
    return dict(violations=problems, operational=debt, exempt=dict(ignored), migrations=len(old_migrations))


def reviewed_paths():
    # Pinned positives from the attributed import, confirmed by source comparison.
    # No project directory, framework idiom or generic declaration is a positive.
    samples = (
        "src/BuildingBlocks/Eventing/Outbox/OutboxDispatcher.cs",
        "src/BuildingBlocks/Web/Realtime/PresenceTracker.cs",
        "src/Modules/Identity/Modules.Identity/Authorization/RequiredPermissionAuthorizationHandler.cs",
        "src/Modules/Multitenancy/Modules.Multitenancy/Services/TenantService.cs",
        "src/Modules/Webhooks/Modules.Webhooks/Services/WebhookDispatcher.cs",
        "src/BuildingBlocks/Jobs/LogJobFilter.cs",
        "src/BuildingBlocks/Mailing/Services/SendGridMailService.cs",
        "src/BuildingBlocks/Quota/InMemoryQuotaService.cs",
        "src/BuildingBlocks/Quota/QuotaEnforcementMiddleware.cs",
        "src/BuildingBlocks/Quota/RedisQuotaService.cs",
        "src/BuildingBlocks/Web/Frontend/FrontendOriginResolver.cs",
        "src/BuildingBlocks/Web/Health/HealthEndpoints.cs",
        "src/Modules/Auditing/Modules.Auditing/Core/Audit.cs",
        "src/Modules/Auditing/Modules.Auditing/Core/AuditBackgroundWorker.cs",
        "src/Modules/Auditing/Modules.Auditing/Core/ChannelAuditPublisher.cs",
        "src/Modules/Auditing/Modules.Auditing/Core/DefaultAuditClient.cs",
        "src/Modules/Auditing/Modules.Auditing/Core/SecurityAudit.cs",
        "src/Modules/Auditing/Modules.Auditing/Features/v1/GetAuditSummary/GetAuditSummaryQueryHandler.cs",
        "src/Modules/Auditing/Modules.Auditing/Features/v1/GetAudits/GetAuditsQueryHandler.cs",
        "src/Modules/Auditing/Modules.Auditing/Features/v1/GetExceptionAudits/GetExceptionAuditsQueryHandler.cs",
        "src/Modules/Auditing/Modules.Auditing/Infrastructure/Http/AuditHttpMiddleware.cs",
        "src/Modules/Auditing/Modules.Auditing/Infrastructure/Http/HttpBodyReader.cs",
        "src/Modules/Billing/Modules.Billing/Data/Configurations/BillingPlanConfiguration.cs",
        "src/Modules/Billing/Modules.Billing/Domain/Invoice.cs",
        "src/Modules/Catalog/Modules.Catalog/Domain/Product.cs",
        "src/Modules/Chat/Modules.Chat/Domain/ChatChannel.cs",
        "src/Modules/Chat/Modules.Chat/Domain/Message.cs",
        "src/Modules/Files/Modules.Files/Services/FileStorageRelocator.cs",
        "src/Modules/Identity/Modules.Identity/Features/v1/Groups/UpdateGroup/UpdateGroupCommandHandler.cs",
        "src/Modules/Identity/Modules.Identity/Services/ImpersonationGrantService.cs",
        "src/Modules/Multitenancy/Modules.Multitenancy/Features/v1/UpdateTenantTheme/UpdateTenantThemeCommandValidator.cs",
        "src/Modules/Multitenancy/Modules.Multitenancy/Provisioning/TenantProvisioningService.cs",
        "src/Modules/Notifications/Modules.Notifications/IntegrationEventHandlers/BillingEmailBodies.cs",
    )
    if len(set(samples)) != len(samples):
        raise ValueError("Duplicate reference in inheritance controls")
    return samples


def lineage_digest(data):
    # Whole blobs only. Preserve comments, whitespace, instruction order and literals
    # except for the reviewed aliases. Looser AST hits always require a separate review.
    raw = data.removeprefix(b"\xef\xbb\xbf").replace(b"\r\n", b"\n")
    normalized = re.sub(rb"GhaylStack|FSH\.Starter|FSH", b"<alias>", raw)
    return hashlib.sha256(normalized).digest()


def inspect_contents(contents, known, detected):
    for path, data in contents:
        # Match by content before path-based exceptions, including renames and duplicates.
        if lineage_digest(data) in known:
            detected.append(path)
        yield path, data


COMPARISON_SHA256 = "fc1b398322585d79868df005035342cf37629fe85b4a0451b1d4d843c8d9174b"
COMPARISON_COUNT = 428


def read_comparisons(raw, baseline):
    """Require an intact, independently compiled register of mandatory review inputs."""
    normalized = raw.replace(b"\r\n", b"\n")
    if hashlib.sha256(normalized).hexdigest() != COMPARISON_SHA256:
        raise ValueError("Unreviewed comparison register")
    expected = {}
    unique = set()
    bodies = 0
    for line in normalized.decode("utf8").splitlines():
        path, oid, reference, count, fingerprint = line.split("\t")
        if (baseline.get(path) != ("100644", "blob", oid) or not path.endswith(".cs")
                or not re.fullmatch("[a-f0-9]{40}", reference)
                or not re.fullmatch("[a-f0-9]{64}", fingerprint) or not re.fullmatch("[1-9][0-9]*", count)
                or path in expected or fingerprint in unique):
            raise ValueError("Invalid or duplicate runtime comparison")
        bodies += int(count)
        unique.add(fingerprint)
        expected[path] = bytes.fromhex(fingerprint)
    if len(expected) != COMPARISON_COUNT or bodies != 505:
        raise ValueError("Missing runtime comparisons")
    return expected


def pending_controls(baseline):
    source = Path(__file__).with_name("runtime-comparisons.tsv")
    expected = read_comparisons(source.read_bytes(), baseline)
    for path, raw in blobs({p: baseline[p] for p in expected}):
        if lineage_digest(raw) != expected[path]:
            raise ValueError("Review input does not match the historical tree")
    return {h: p for p, h in expected.items()}


def find_pending(contents, expected, detections):
    for path, data in contents:
        if (source := expected.get(lineage_digest(data))) is not None:
            detections.append({"path": path, "control": source})
        yield path, data


def scan(commit):
    baseline, subject = listing(BASE), listing(commit)
    reviewed = {p: baseline[p] for p in reviewed_paths()}
    known = {lineage_digest(data) for _, data in blobs(reviewed)}
    if len(known) != len(reviewed):
        raise ValueError("Missing or ambiguous known implementation fingerprint")
    detected = []
    pending = []
    controls = pending_controls(baseline)
    contents = inspect_contents(find_pending(blobs(subject), controls, pending), known, detected)
    report = compare(baseline, subject, blobs(baseline), contents)
    report["inherited"] = detected
    report["pendingComparisons"] = pending
    report["comparisonControls"] = len(controls)
    report["reviewedFingerprints"] = len(known)
    inventory = {p:{"mode":mode, "oid":oid} for p,(mode,_,oid) in subject.items()}
    report.update(commit=commit, files=len(inventory), base=BASE, tree=git("rev-parse", commit+"^{tree}").decode().strip())
    return report, inventory


if __name__ == "__main__":
    import sys
    subject = git("rev-parse", "HEAD").decode().strip()
    out, _ = scan(subject)
    print(json.dumps(out, ensure_ascii=True, indent=2))
    sys.exit(int(bool(out["violations"])))
