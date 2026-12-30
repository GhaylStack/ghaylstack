"""Fail closed on unsigned, stale, mismatched, incomplete or adverse release evidence."""
from __future__ import annotations
import argparse
import base64
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from evidence import Incomplete, Failed, count, digest, label, passed, require, strict_json, validate
from scan import BASE, git, scan

VERIFIED = "VERIFIED INDEPENDENT"
REJECTED = "NOT INDEPENDENT"
UNKNOWN = "VERIFICATION INCOMPLETE"
ROLES = ("04", "20", "29", "30")
REPO = "GhaylStack/ghaylstack"
BASE_REFERENCES = {
    "44412b23675b76fc38ddc8eefba93f60f0127be0",
    "44b952ef9585421c110b01703cd71e9a0f91de02",
    "723293c7a1337f7eb968e7f68afb6df7e8dadbf7",
    "7d4ba8fb6d86f9c20b6419e6b48ff47f94a9cdb7",
}
ZERO = ("inheritedImplementations", "unverifiedOrigins", "directLegacyDependencies",
        "transitiveLegacyDependencies", "unresolvedClones", "operationalLegacyIdentifiers",
        "lostFunctions", "failedAcceptance", "skippedAcceptance", "criticalVulnerabilities",
        "highVulnerabilities", "licenseViolations", "lostRecords", "lostFiles", "unreviewedExceptions")
CHECKS = (
    "gitHistory", "ast", "semantic", "tokens", "structure", "clones", "fingerprints",
    "dependencyGraph", "composition", "artifacts", "assets", "generatedSources",
    "solution", "docker", "localStartup", "api", "identity", "authorization", "tenantIsolation",
    "storage", "events", "realtime", "webhooks", "admin", "dashboard", "accessibility",
    "arabic", "english", "mobile", "cli", "templates", "ecosystem", "upgrade", "restore", "rollback",
    "dataIntegrity", "protectedData", "performance", "security", "licenses", "independentReview",
)
EVIDENCE = ("provenance", "sbom", "acceptance", "coverage", "performance", "security",
            "licenses", "migration", "quality", "compatibility", "repositories", "artifacts")
SHA = re.compile(r"[a-f0-9]{40}")
SPKI = bytes.fromhex("302a300506032b6570032100")  # Standard DER SubjectPublicKeyInfo for Ed25519.


def b64(value):
    require(isinstance(value, str), "base64 value")
    return base64.b64decode(value, validate=True)


def signed(envelope, trust):
    """Every favorable decision needs all four reviewers and a distinct owner signature."""
    raw = b64(envelope["payload"])
    record = strict_json(raw)
    # An unauthenticated declaration may only add a required signer. No decision is
    # returned until every required key has verified the exact same bytes.
    roles = (*ROLES, "owner") if record["decision"] == VERIFIED else ROLES
    signatures = envelope["signatures"]
    require(isinstance(trust, dict) and isinstance(signatures, dict), "reviewer keys")
    openssl = shutil.which("openssl")
    require(openssl, "OpenSSL not found")
    seen = set()
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        body, public, sig = root / "body", root / "key.der", root / "signature"
        body.write_bytes(raw)
        for role in roles:
            key = b64(trust[role])
            require(key.startswith(SPKI) and len(key) == len(SPKI)+32 and key not in seen, "distinct Ed25519 public keys")
            seen.add(key)
            signature = b64(signatures[role])
            require(len(signature) == 64, "signature length")
            public.write_bytes(key)
            sig.write_bytes(signature)
            check = subprocess.run([openssl, "pkeyutl", "-verify", "-pubin", "-inkey", str(public),
                                    "-keyform", "DER", "-rawin", "-in", str(body), "-sigfile", str(sig)],
                                   capture_output=True, timeout=10, check=False)
            require(check.returncode == 0, "unverified signature for role " + role)
    return record


def approved_release(doc, requested):
    """Bind review to the artifacts even when no publisher supplied independent inputs."""
    approval = doc.get("ownerApproval")
    require(isinstance(approval, dict) and set(approval) == {"commit", "version", "sha256", "api", "migrator"},
            "complete owner approval")
    require(approval["commit"] == doc["commit"] and label(approval["version"]) and digest(approval["sha256"]),
            "owner approval for the reviewed commit and manifest")
    for image in ("api", "migrator"):
        value = approval[image]
        require(isinstance(value, str) and (value == "" or (value.startswith("sha256:") and digest(value[7:]))),
                "invalid image digest in owner approval")
    if requested is not None:
        passed(approval == requested, "owner release approval or artifact digest mismatch")
    return approval


def review(doc, local, files, release=None):
    require(doc["schema"] == "ghayl.independence.v2", "schema")
    require(doc["repository"] == REPO and doc["commit"] == local["commit"] and doc["tree"] == local["tree"],
            "evidence targets a different repository, commit or tree")
    require(isinstance(doc["references"], list) and all(SHA.fullmatch(h) for h in doc["references"])
            and len(set(doc["references"])) == len(doc["references"]), "valid reference pins")
    require(doc["baseline"] == BASE and BASE_REFERENCES.issubset(set(doc["references"])), "comparison set")
    now = dt.datetime.now(dt.timezone.utc)
    start, end = (dt.datetime.fromisoformat(doc[key].replace("Z","+00:00")) for key in ("issuedAt","expiresAt"))
    require(start <= now < end, "expired or future evidence")
    require(doc["decision"] in (VERIFIED, REJECTED, UNKNOWN), "decision")
    require(doc["decision"] != UNKNOWN, "incomplete committee review")
    passed(doc["decision"] == VERIFIED, "negative committee decision")
    release = approved_release(doc, release)
    people = doc["reviewers"]
    require(isinstance(people, dict) and all(isinstance(people[r], str) and people[r].strip() for r in ROLES), "reviewers")
    reviewers = {people[r].strip().casefold() for r in ROLES}
    require(len(reviewers) == len(ROLES), "duplicate reviewer")
    require(type(doc["qualityTenths"]) is int and 0 <= doc["qualityTenths"] <= 100, "quality score")
    passed(doc["qualityTenths"] >= 95, "quality threshold")
    require(set(doc["counts"]) == set(ZERO) and set(doc["reports"]) == set(EVIDENCE)
            and set(people) == set(ROLES) and all(label(v) for v in people.values()), "committee or report scope")
    for k in ZERO:
        require(count(doc["counts"][k]), "count " + k)
        passed(doc["counts"][k] == 0, k)
    for k in CHECKS:
        item = doc["checks"][k]
        require(digest(item["evidence"]) and count(item["executed"]) and item["executed"] > 0, "missing measurement " + k)
        require(item["result"] in ("pass","fail"), "incomplete " + k)
        passed(item["result"] == "pass", k)
    require(set(doc["checks"]) == set(CHECKS), "check vocabulary")
    for k in EVIDENCE:
        require(digest(doc["reports"][k]), "report " + k)
    payloads = doc["attachments"]
    require(isinstance(payloads, dict), "attachments")
    blobs = {}
    for h, data in payloads.items():
        blob = blobs[h] = b64(data)
        require(blob and digest(h) and hashlib.sha256(blob).hexdigest() == h, "invalid evidence digest")
    require(all(doc["reports"][k] in payloads for k in EVIDENCE), "missing report bytes")
    require(all(doc["checks"][k]["evidence"] in payloads for k in CHECKS), "missing check bytes")
    scope = doc["repositories"]
    require(isinstance(scope, dict) and REPO in scope and scope[REPO] == doc["commit"], "repository inventory")
    require(all(isinstance(key,str) and key.strip() and SHA.fullmatch(value) for key,value in scope.items()), "repository pins")
    require(type(doc["organizationCount"]) is int and doc["organizationCount"] == len(scope), "repository count")
    require(doc["organizationComplete"] is True, "incomplete repository census")
    approved = os.environ.get("GHAYL_REPOSITORY_SET_SHA256")
    require(digest(approved) and hashlib.sha256(("\n".join(sorted(scope))+"\n").encode()).hexdigest() == approved,
            "repository scope not approved")
    require(set(doc["files"]) == set(files) and files, "exact file inventory")
    components = set()
    for name, ref in files.items():
        f = doc["files"][name]
        require(f["oid"] == ref["oid"] and f["mode"] == ref["mode"], "source file identity")
        require(f["origin"] in ("original", "licensed-third-party", "generated", "history", "migration", "attribution"),
                "unverified file origin")
        require(f["evidence"] in payloads and f["component"] and f["author"], "file evidence")
        require(isinstance(f["author"],str) and f["author"].strip() and
                f["author"].strip().casefold() not in reviewers, "reviewer also wrote a subject file")
        if name.startswith(("src/", "clients/", "deploy/", "templates/")):
            require(f["origin"] not in ("history", "attribution") or name.endswith((".md", ".txt", "LICENSE")),
                    "runtime file marked historical")
        if f["origin"] == "migration":
            require(name.startswith("src/Host/GhaylStack.Migrations.PostgreSQL/"), "misplaced migration entry")
        components.add(f["component"])
    require(components == set(doc["modules"]), "missing module evaluations")
    sensitive = 0
    for measurement in doc["modules"].values():
        score = measurement["qualityTenths"]
        require(count(score) and score <= 100 and type(measurement["sensitive"]) is bool, "module review")
        passed(score >= 95, "module quality threshold")
        if measurement["sensitive"]:
            sensitive += 1
            total, hit = measurement["lines"], measurement["covered"]
            require(count(total) and count(hit) and total > 0 and total >= hit, "invalid sensitive coverage")
            passed(10*hit >= 9*total, "sensitive coverage below 90%")
    require(sensitive, "no sensitive coverage")
    validate(doc, blobs, release)
    return VERIFIED


def decide(local, files, bundle, trust, release=None):
    if local["inherited"]:
        return REJECTED, "confirmed implementation fingerprints remain"
    if local["operational"] or local["violations"]:
        return REJECTED, "legacy operational references or integrity policy violations"
    if local.get("comparisonControls") != 428 or local.get("pendingComparisons") != []:
        return UNKNOWN, "runtime comparison register is incomplete or unresolved"
    if not bundle or not trust:
        return UNKNOWN, "independent evidence or external reviewer trust is unavailable"
    try:
        doc = signed(bundle, trust)
        return review(doc, local, files, release), "independent evidence and source inventory verified"
    except Failed as e:
        return REJECTED, str(e)
    except Incomplete as e:
        return UNKNOWN, str(e)
    except (OSError, KeyError, ValueError, TypeError, IndexError, AttributeError, RecursionError, OverflowError, subprocess.SubprocessError):
        return UNKNOWN, "invalid evidence or unavailable verifier"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--publish", action="store_true")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    commit = git("rev-parse","HEAD").decode().strip()
    if os.getenv("GITHUB_SHA") and os.environ["GITHUB_SHA"] != commit:
        raise Incomplete("checkout does not match the workflow subject")
    local, files = scan(commit)
    bundle = strict_json(args.evidence.read_bytes()) if args.evidence and args.evidence.is_file() else None
    trust = strict_json(os.environ.get("GHAYL_REVIEW_KEYS") or "{}")
    release = None
    if args.publish:
        release = {k:os.environ.get("GHAYL_"+k.upper(), "") for k in ("version","sha256","api","migrator")}
        release["commit"] = commit
    state, reason = decide(local, files, bundle, trust, release)
    summary = {"status":state, "reason":reason, "subject":commit, "tree":local["tree"],
               "files":len(files), "operational":len(local["operational"]), "violations":len(local["violations"]),
               "knownInherited":local["inherited"], "historicalMigrations":local["migrations"],
               "comparisonControls":local["comparisonControls"],
               "pendingComparisons":len(local["pendingComparisons"])}
    print(json.dumps(summary, indent=2))
    if args.output:
        args.output.write_text(json.dumps(summary, indent=2)+"\n", encoding="utf8")
    return 0 if state == VERIFIED else 1 if state == REJECTED else 2


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as exc:
        print(UNKNOWN + " (" + type(exc).__name__ + ")", file=sys.stderr)
        sys.exit(2)
