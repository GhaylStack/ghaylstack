"""Produce and replay an unsigned source-composition report without fetching or executing target code."""
from __future__ import annotations

import argparse
from collections import Counter
import csv
import io
from pathlib import Path
import re
import subprocess
import sys

from dotnet import dotnet
from javascript import npm
from model import BASE, LEGACY, MAIN, SHA, Report, Tree, check, encode, git, read_pins, sha, strict
from provenance import provenance
from packages import packages

LIMITS = [
    "Source inventory, plus any explicitly listed local package pair. Build reproducibility and public releases are unverified.",
    "Lock and cache metadata are publisher or repository declarations. No package signature or source origin assurance.",
    "Unresolved, optional and conditional references have no invented graph edges. npm ranges are not independently solved.",
    "A local restore with matching inputs is an observation. Its original environment, aliases and build identity are unverified.",
    "Static MSBuild and script inspection does not evaluate dynamic imports, tasks, project conditions or downloaded payloads.",
    "No registry calls, container layer analysis, browser inventory, native mobile build or package execution.",
    "No authorship inference from hashes, license clearance, vulnerability opinion, legal decision or release approval.",
]


def evidence(report):
    counts = report.coverage()
    seen = set()
    stack = [report.root]
    while stack:
        ref = stack.pop()
        if ref not in seen:
            seen.add(ref)
            stack.extend(report.depends.get(ref, ()))
    counts["reachableComponents"] = len(seen) - 1
    for missing in sorted(report.components.keys() - seen):
        report.gap("disconnected-component", missing, report.components[missing]["name"])
    if len(seen) - 1 != len(report.components):
        counts.update(report.coverage())
    diff = Counter((row[0], row[1]) for row in report.rows["ledger-diff"])
    counts["ledgerDiff"] = {a + "/" + b: n for (a, b), n in diff.items()}
    evidence = report.rows["licenses"]
    counts["packageOccurrences"] = dict(Counter(row[1] + "/" + row[6] for row in evidence
                                                if row[1] in ("npm", "nuget", "pypi")))
    counts["npmIdentities"] = len({(row[2], row[3]) for row in evidence
                                   if row[1] == "npm" and row[6] in ("direct", "transitive")})
    counts["restoreStatus"] = dict(Counter(x[1] for x in report.rows["restores"]))
    counts["fontEvidence"] = dict(Counter(row[-1] for row in report.rows["assets"] if row[0] == "font"))
    counts["legacyPackageNames"] = dict(Counter(row[6] for row in evidence if row[1] in
                                               ("nuget", "npm", "pypi") and LEGACY.search(row[2])))
    return counts


def opinion(t, counts):
    obs = counts["observations"]
    names = sum(counts["legacyPackageNames"].values())
    markers = counts["legacyMarkers"].get("source-review", 0)
    package_status = ("The two local NuGet packages matched the supplied subject, digest manifest and revision "
                      "metadata. See archive-members.csv and cli-dependencies.csv for their inspected contents. "
                      "The build log digest links these inputs without independently authenticating them."
                      if "localPackages" in counts["checks"] else
                      "No binary distribution package was supplied for this source-only observation.")
    text = [
        "# License and composition review", "",
        f"Subject {t.name} at {t.commit}  ", f"Git tree {t.tree}  ",
        "Role 29 · unsigned evidence · verification incomplete", "",
        "Hold the license gate pending independent review. This record grants no release approval.", "",
        f"The census covers {counts['files']} tracked file paths. The CycloneDX inventory contains "
        f"{counts['components']} occurrence-specific components and {counts['uniqueGraphEdges']} distinct edges. "
        f"Graph traversal from the root reached {counts['reachableComponents']} components.",
        "",
        f"Name checks found {names} legacy markers in inventoried NuGet, npm and Python package names. "
        f"Separate source and configuration screening flagged {markers} paths including any test matches. "
        "Review legacy.csv for attribution, compatibility and audit contexts. Shared or renamed source can "
        "escape name checks. Empty observed counts cannot establish independence.",
        "",
        f"Observed NuGet graphs cover {obs.get('srcGraphs', 0)} of {obs.get('srcProjects', 0)} source projects. "
        f"{obs.get('npmLocks', 0)} npm locks contain {obs.get('npmDirectOccurrences', 0)} direct and "
        f"{obs.get('npmTransitiveOccurrences', 0)} transitive occurrences. "
        "Inspect restores.csv and restore-inputs.csv before using the package details.",
        "", package_status,
        "",
        "Reconcile ledger-diff.csv against current manifests, package evidence and actual distribution targets. "
        "Retain the original upstream copyright and permission notices wherever applicable. "
        "Review vendor changes, font terms, icon notices, artwork permissions and generated outputs separately. "
        "The source notices do not establish that each distributed artifact contains them.",
        "",
        "Independent legal counsel should examine the exact shipped files, applicable terms, modification notices, "
        "source availability, attribution and licensing choices. Review gaps.csv and the limits below before relying "
        "on this record.", "", "## Limits", "", *["- " + s for s in LIMITS], "",
    ]
    return "\n".join(text).encode()


def compare_annex(report):
    """Historical ledgers remain visible even if a separate observed snapshot reconciles them."""
    for kind in ("nuget", "npm"):
        key = kind + "-observed.csv"
        if key not in report.extra:
            continue
        matches = [p for p, data in report.t.files.items() if p.startswith("licenses/") and
                   p.endswith(".csv") and data.replace(b"\r\n", b"\n") == report.extra[key]]
        report.checks[kind + "ObservedCopies"] = matches


def generate(tree, baseline, restores, cache, package_dir=None):
    report = Report(tree)
    npm(report)
    dotnet(report, restores, cache)
    provenance(report, baseline)
    if package_dir:
        packages(report, package_dir, cache)
    compare_annex(report)
    counts = evidence(report)
    files = report.content()
    files["opinion.md"] = opinion(tree, counts)
    program = Path(__file__).resolve().parent
    summary = {
        "schema": "ghayl.compliance.observation.v1", "repository": tree.name, "commit": tree.commit,
        "tree": tree.tree, "baseline": BASE if tree.name == MAIN else None,
        "role": "29", "status": "VERIFICATION INCOMPLETE", "signed": False,
        "buildIdentity": "unverified", "licenseViolations": None, "coverage": counts,
        "files": {k: {"sha256": sha(data), "bytes": len(data)} for k, data in files.items()},
        "tool": {k: sha((program / k).read_bytes().replace(b"\r\n", b"\n")) for k in (
            "audit.py", "dotnet.py", "javascript.py", "model.py", "packages.py", "provenance.py")},
        "limits": LIMITS,
    }
    files["summary.json"] = encode(summary, pretty=True)
    validate(files)
    return files


def validate(files):
    """Check the generated CycloneDX 1.5 subset and cross-file consistency. This is not a schema engine."""
    summary = strict(files["summary.json"])
    check(set(summary["files"]) == set(files) - {"summary.json"}, "output set mismatch")
    for key, meta in summary["files"].items():
        check(meta == {"sha256": sha(files[key]), "bytes": len(files[key])}, "evidence digest mismatch")
    doc = strict(files["sbom.cdx.json"])
    check(doc["bomFormat"] == "CycloneDX" and doc["specVersion"] == "1.5" and doc["version"] == 1,
          "unexpected SBOM profile")
    top = doc["metadata"]["component"]
    check(top["name"] == summary["repository"] and top["version"] == summary["commit"] and
          top["properties"][0]["value"] == summary["tree"], "wrong subject")
    check(doc["compositions"] == [{"aggregate": "incomplete", "assemblies": [top["bom-ref"]]}],
          "misstated composition coverage")
    refs = {top["bom-ref"]}
    for component in doc["components"]:
        ref = component["bom-ref"]
        check(component["type"] in ("file", "library", "application", "container") and
              component["name"] and ref and ref not in refs, "invalid or duplicate component")
        refs.add(ref)
        for item in component.get("hashes", []):
            lengths = {"SHA-1": 40, "SHA-256": 64, "SHA-384": 96, "SHA-512": 128}
            check(len(item["content"]) == lengths.get(item["alg"]) and
                  re.fullmatch("[0-9a-f]+", item["content"]), "malformed hash")
    seen = set()
    edges = set()
    for group in doc["dependencies"]:
        ref, children = group["ref"], group["dependsOn"]
        check(ref in refs and ref not in seen and len(set(children)) == len(children) and set(children) <= refs,
              "invalid dependency")
        seen.add(ref)
        edges.update((ref, child) for child in children)
    inventory = list(csv.DictReader(io.StringIO(files["licenses.csv"].decode())))
    check(len(inventory) == len(refs) - 1 and {row["ref"] for row in inventory} == refs - {top["bom-ref"]},
          "SBOM and license occurrences differ")
    ledger = csv.DictReader(io.StringIO(files["edges.csv"].decode()))
    check(edges == {(row["parent"], row["child"]) for row in ledger if row["child"]}, "edge ledger differs")
    check(summary["coverage"]["uniqueGraphEdges"] == len(edges), "incorrect edge count")
    check(summary["coverage"]["files"] == len(list(csv.DictReader(io.StringIO(files["files.csv"].decode())))),
          "incorrect tree coverage")
    check(all(not re.search(rb'(?i)([a-z]:[\\/]+(?:users|windows)[\\/]|[",]/(?:home|users)/[^/]+/)', data)
              for data in files.values()), "local path in exported reports")


def deliver(folder, files, verify):
    if verify:
        check(folder.is_dir() and not folder.is_symlink(), "missing evidence folder")
        check({p.name for p in folder.iterdir()} == set(files), "wrong evidence set")
        for name, raw in files.items():
            path = folder / name
            check(path.is_file() and not path.is_symlink() and path.read_bytes() == raw,
                  "evidence replay mismatch in " + name)
    else:
        check(not folder.exists(), "output exists, choose a fresh directory or use --check")
        folder.mkdir(parents=True)
        for name, raw in files.items():
            with (folder / name).open("xb") as file:
                file.write(raw)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--repo", type=Path, required=True, help="local primary repository")
    p.add_argument("--out", type=Path, required=True, help="evidence parent, one subdirectory per commit")
    target = p.add_mutually_exclusive_group(required=True)
    target.add_argument("--commit", help="primary full commit SHA")
    target.add_argument("--pins", type=Path, help="public baseline pin file for all fifteen repositories")
    p.add_argument("--peers", type=Path, help="local public sibling repository parent")
    p.add_argument("--restore-root", type=Path, help="optional primary source checkout with narrowly matched obj files")
    p.add_argument("--cache", type=Path, help="optional local NuGet packages directory")
    p.add_argument("--packages", type=Path, help="optional directory with local nupkgs and manifest.json")
    p.add_argument("--check", action="store_true", help="replay and compare output bytes")
    args = p.parse_args()
    if args.pins:
        check(args.peers is not None and args.restore_root is None and args.packages is None,
              "portfolio requires --peers without restore or package inputs")
        scope = read_pins(args.pins)
    else:
        check(SHA.fullmatch(args.commit), "full commit id required")
        scope = {MAIN: args.commit}
    baseline = Tree.load(args.repo, MAIN, BASE)
    for name, commit in scope.items():
        repo = args.repo if name == MAIN else args.peers / name.split("/")[1]
        if name == MAIN:
            check(commit == BASE or git(repo, "merge-base", BASE, commit).decode().strip() == BASE,
                  "primary commit is not a descendant of the baseline")
        tree = baseline if name == MAIN and commit == BASE else Tree.load(repo, name, commit)
        files = generate(tree, baseline if name == MAIN else None, args.restore_root, args.cache, args.packages)
        deliver(args.out / commit, files, args.check)
        summary = strict(files["summary.json"])
        print("replayed" if args.check else "recorded", name, commit, summary["coverage"]["components"],
              sha(files["summary.json"]), flush=True)


if __name__ == "__main__":
    try:
        main()
    except (KeyError, IndexError, ValueError, OSError, subprocess.SubprocessError) as err:
        print("Evidence incomplete:", str(err) if isinstance(err, ValueError) else type(err).__name__, file=sys.stderr)
        sys.exit(2)
