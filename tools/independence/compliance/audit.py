"""Produce and replay an unsigned source-composition report without fetching or executing target code.

To refresh the optional license snapshots, collect a full Git commit into a fresh --out
directory with its matching --restore-root and --cache. Review gaps.csv and the two
observations under <out>/<commit> before copying them with their original columns.

  npm-observed.csv    -> licenses/current/npm-licenses.csv
  nuget-observed.csv  -> licenses/current/nuget-licenses.csv

Keep the historical CSVs directly under licenses/ intact. Commit both snapshots together,
then collect the new commit into a fresh directory and repeat that command with --check.
Either tracked snapshot activates comparison of both. Review ledger-diff.csv for current
changes and historical-ledger-diff.csv for the original comparison. With neither snapshot,
ledger-diff.csv retains the historical comparison.

Collection and replay exit 2 for any gap in gaps.csv, an incomplete graph or a current
snapshot difference. See gap-stages.csv for the stage that produced each gap.
Exact copies may still lack evidence.
This report grants no license or release approval.
"""
from __future__ import annotations

import argparse
from collections import Counter
import csv
import io
from pathlib import Path
import re
import subprocess
import sys

from build_inputs import build_inputs
from dotnet import dotnet
from graph import DEPENDENCY_EVIDENCE, Inventory, compile_graph, label
from javascript import npm
from ledgers import compare_current, diff_counts, verify_ledger_summary
from model import BASE, LEGACY, MAIN, SHA, Tree, check, encode, git, read_pins, sha, strict, table
from provenance import provenance
from packages import packages

STAGES = ("throughLedgerComparison", "provenance", "buildInputs", "localPackages", "graphFinalization")

LIMITS = [
    "Source inventory, plus any explicitly listed local package pair. Build reproducibility and public releases are unverified.",
    "Lock and cache metadata are publisher or repository declarations. No package signature or source origin assurance.",
    "Unresolved, optional and conditional references have no invented graph edges. npm ranges are not independently solved.",
    "Only evidenced adjacency appears in the SBOM. See adjacency.csv for status and edges.csv for raw requests.",
    f"In {DEPENDENCY_EVIDENCE}, follow additionalVia from each extra component back to the SBOM walk or the root. "
    "Known targets cover only the observed part of each incomplete set.",
    "File versions identify byte payloads. Source revisions do not imply publisher versions or verified release builds.",
    "A local restore with matching inputs is an observation. Its original environment, aliases and build identity are unverified.",
    "Static MSBuild and script inspection does not evaluate dynamic imports, tasks, project conditions or downloaded payloads.",
    "No registry calls, container layer analysis, browser inventory, native mobile build or package execution.",
    "No authorship inference from hashes, license clearance, vulnerability opinion, legal decision or release approval.",
]


def stage_counts(rows):
    counts = dict.fromkeys(STAGES, 0)
    for *_, stage in rows:
        check(stage in counts, "invalid gap stage")
        counts[stage] += 1
    return counts


def evidence(report):
    report.finalize()
    report.close_stage("graphFinalization")
    counts = report.coverage()
    counts["gapStages"] = stage_counts(report.rows["gap-stages"])
    counts["reachableComponents"] = counts["checks"]["dependencyGraph"]["observedReachableComponents"]
    if "currentLedgers" in counts["checks"]:
        counts["checks"]["currentLedgers"]["collectionGaps"] = counts["tables"]["gaps"]
    counts["ledgerDiff"] = diff_counts(report.rows["ledger-diff"])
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


def gap_summary(counts):
    stages = counts["gapStages"]
    return (f"gaps.csv contains {counts['tables']['gaps']} gap rows. "
            f"The checkpoint through ledger comparison accounts for {stages['throughLedgerComparison']}, "
            f"provenance for {stages['provenance']}, build inputs for {stages['buildInputs']}, "
            f"local package inspection for {stages['localPackages']} and graph finalization for "
            f"{stages['graphFinalization']}. See gap-stages.csv for the individual rows.")


def graph_summary(graph):
    states = graph["states"]
    peers = graph["unresolvedByRelation"].get("peerDependencies-optional", {})
    return (f"Missing dependency sets total {graph['missingAdjacencies']} "
            f"({states.get('unresolved', 0)} unresolved, {states.get('unverified', 0)} unverified, "
            f"{states.get('missing-version', 0)} missing a version). "
            f"Separately, edges.csv has {graph['unresolvedRequests']} requests with no target across "
            f"{graph['unresolvedParents']} distinct parents, including {peers.get('requests', 0)} optional "
            f"npm peer requests across {peers.get('parents', 0)} distinct parents. "
            f"{DEPENDENCY_EVIDENCE} records {graph['observedEdges'] - graph['serializedEdges']} distinct edges "
            f"from incomplete sets. Following these edges reaches "
            f"{graph['observedReachableComponents'] - graph['reachableComponents']} additional components. "
            f"The count outside all observed paths is {graph['ids'] - 1 - graph['observedReachableComponents']}.")


def opinion(repository, commit, tree, counts):
    obs = counts["observations"]
    graph = counts["checks"]["dependencyGraph"]
    names = sum(counts["legacyPackageNames"].values())
    markers = counts["legacyMarkers"].get("source-review", 0)
    ledger_note = (
        f"Current snapshot differences total {counts['checks']['currentLedgers']['differences']}. "
        "Compare ledger-diff.csv with the current snapshots and historical-ledger-diff.csv with the root ledgers. "
        "An empty diff can reproduce incomplete evidence. Check gaps.csv for missing observations and metadata. "
        if "historicalLedgerDiff" in counts else
        "Reconcile ledger-diff.csv against current manifests, package evidence and actual distribution targets. "
    )
    package_status = ("The two local NuGet packages matched the supplied subject, digest manifest and revision "
                      "metadata. See archive-members.csv and cli-dependencies.csv for their inspected contents. "
                      "The build log digest links these inputs without independently authenticating them."
                      if "localPackages" in counts["checks"] else
                      "No binary distribution package was supplied for this source-only observation.")
    text = [
        "# License and composition review", "",
        f"Subject {repository} at {commit}  ", f"Git tree {tree}  ",
        "Role 29 · unsigned evidence · verification incomplete", "",
        "Hold the license gate pending independent review. This record grants no release approval.", "",
        gap_summary(counts), "",
        f"The census covers {counts['files']} tracked file paths. The ledger contains "
        f"{counts['components']} occurrence-specific components and {counts['uniqueGraphEdges']} distinct edges. "
        f"Traversal of observed edges reached {counts['reachableComponents']} components.",
        "",
        f"The CycloneDX graph has {graph['adjacencies']} evidenced dependency sets for {graph['ids']} IDs, "
        f"including the root. Its {graph['serializedEdges']} edges reach {graph['reachableComponents']} components. "
        f"{graph_summary(graph)} Inspect adjacency.csv for incomplete sets. "
        "A missing target reflects the collector's search. Runtime presence and version compatibility remain unverified.",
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
        ledger_note +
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
        report.checks[kind + "ObservedCopies"] = sorted(matches)


def generate(tree, baseline, restores, cache, package_dir=None):
    report = Inventory(tree)
    npm(report)
    dotnet(report, restores, cache)
    historical = compare_current(report)
    report.close_stage("throughLedgerComparison")
    provenance(report, baseline)
    report.close_stage("provenance")
    build_inputs(report)
    report.close_stage("buildInputs")
    if package_dir:
        packages(report, package_dir, cache)
    report.close_stage("localPackages")
    compare_annex(report)
    counts = evidence(report)
    if historical is not None:
        counts["historicalLedgerDiff"] = historical
    files = report.content()
    files["opinion.md"] = opinion(tree.name, tree.commit, tree.tree, counts)
    program = Path(__file__).resolve().parent
    summary = {
        "schema": "ghayl.compliance.observation.v2", "repository": tree.name, "commit": tree.commit,
        "tree": tree.tree, "baseline": BASE if tree.name == MAIN else None,
        "role": "29", "status": "VERIFICATION INCOMPLETE", "signed": False,
        "buildIdentity": "unverified", "licenseViolations": None, "coverage": counts,
        "files": {k: {"sha256": sha(data), "bytes": len(data)} for k, data in files.items()},
        "tool": {k: sha((program / k).read_bytes().replace(b"\r\n", b"\n")) for k in (
            "audit.py", "build_inputs.py", "central.py", "dotnet.py", "graph.py", "javascript.py", "model.py",
            "ledgers.py", "packages.py", "provenance.py")},
        "limits": LIMITS,
    }
    files["summary.json"] = encode(summary, pretty=True)
    validate(files)
    return files


def records(files, key):
    return csv.DictReader(io.StringIO(files[key + ".csv"].decode()))


def source_rows(files, key):
    """Keep empty fields distinct from missing columns, including in empty inventories."""
    path = key + ".csv"
    check(path in files, "missing " + path)
    columns = Inventory.COLUMNS[key].split()
    try:
        reader = csv.reader(io.StringIO(files[path].decode(), newline=""), strict=True)
        check(next(reader, None) == columns, "incorrect columns in " + path)
        rows = [tuple(row) for row in reader]
    except csv.Error as exc:
        raise ValueError("malformed CSV in " + path) from exc
    check(all(len(row) == len(columns) for row in rows), "incorrect field count in " + path)
    return rows


def verify_accounting(files, coverage, edges, gaps, stats, findings):
    staged = source_rows(files, "gap-stages")
    check(Counter(row[:3] for row in staged) == Counter(gaps), "gap stages differ from source rows")
    check(encode(coverage.get("gapStages")) == encode(stage_counts(staged)), "incorrect gap stage counts")
    check(all(label(code) for code, _, _ in gaps) and
          encode(coverage.get("gaps")) == encode(Counter(row[0] for row in gaps)), "incorrect gap coverage")
    graph_rows = [row[:3] for row in staged if row[3] == "graphFinalization"]
    columns = Inventory.COLUMNS["gaps"].split()
    check(table(columns, graph_rows) == table(columns, findings), "graph gaps differ from evidence")
    for key, size in (("edges", len(edges)), ("adjacency", stats["ids"]), ("gaps", len(gaps)),
                      ("gap-stages", len(staged)), ("licenses", stats["ids"] - 1)):
        actual = coverage["tables"].get(key)
        check(type(actual) is int and actual == size, "incorrect table count for " + key)
    optional = sum(stats["unresolvedByRelation"].get(rel, {}).get("requests", 0)
                   for rel in ("peerDependencies-optional", "optionalDependencies-optional"))
    check(encode(coverage["observations"].get("absentOptionalNpmEdges", 0)) == encode(optional),
          "incorrect absent optional npm request count")
    check(encode(coverage["checks"].get("dependencyGraph")) == encode(stats), "incorrect graph coverage")
    check(coverage["components"] == stats["ids"] - 1 and
          coverage["reachableComponents"] == stats["observedReachableComponents"] and
          coverage["uniqueGraphEdges"] == stats["observedEdges"], "incorrect observed graph counts")


def verify_revisions(files, summary, components):
    tracked = {r["file"]: r["sha256"] for r in records(files, "files")}
    payloads = {r["path"]: r["sha256"] for r in records(files, "assets")}
    archives = summary["coverage"]["checks"].get("localPackages", {}).get("artifacts", {})
    bundles = {r["name"]: r["sha256"] for r in archives.values()}
    packaged = {(r["archive"], r["member"]): r["sha256"] for r in records(files, "archive-members")} if bundles else {}
    check(summary["coverage"]["files"] == len(tracked), "incorrect tree coverage")
    verify_ledger_summary(files, tracked, summary["coverage"])
    inventory = list(records(files, "licenses"))
    check(len(inventory) == len(components) and {row["ref"] for row in inventory} == set(components),
          "SBOM and license occurrences differ")
    for row in inventory:
        component = components[row["ref"]]
        check(component.get("version", "") == row["version"], "component version differs from ledger")
        props = {p["name"]: p["value"] for p in component["properties"]}
        check(props["ghayl:ecosystem"] == row["ecosystem"] and props["ghayl:relationship"] == row["relation"],
              "component identity differs from ledger")
        loc = row["location"]
        if row["ecosystem"] == "file":
            if row["relation"] == "packaged":
                digest = packaged.get((row["context"], loc))
            elif row["relation"] == "locally-packed":
                digest = bundles.get(loc)
            else:
                digest = payloads.get(loc)
                if row["relation"] == "tracked":
                    check(digest == tracked.get(loc), "tracked file revision differs from inventory")
            check(digest and component["type"] == "file" and component["version"] == row["integrity"] ==
                  "sha256:" + digest and component["hashes"] == [{"alg": "SHA-256", "content": digest}],
                  "invalid file revision")
        if row["ecosystem"] in {"project", "npm-manifest", "local-project"}:
            commit = props.get("ghayl:source-commit")
            ambiguous = row["ecosystem"] == "local-project" and "ghayl:dependency-source" not in props
            check(ambiguous or (loc in tracked and commit == summary["commit"]), "invalid project revision")
            if row["ecosystem"] == "project":
                check(row["version"] == summary["commit"], "project version differs from subject")


def validate(files):
    """Check the generated CycloneDX 1.5 subset and cross-file consistency. This is not a schema engine."""
    summary = strict(files["summary.json"])
    check(summary["schema"] == "ghayl.compliance.observation.v2", "unsupported observation")
    check(set(summary["files"]) == set(files) - {"summary.json"}, "output set mismatch")
    for key, meta in summary["files"].items():
        check(meta == {"sha256": sha(files[key]), "bytes": len(files[key])}, "evidence digest mismatch")
    doc = strict(files["sbom.cdx.json"])
    check(doc["bomFormat"] == "CycloneDX" and doc["specVersion"] == "1.5" and doc["version"] == 1,
          "unexpected SBOM profile")
    top = doc["metadata"]["component"]
    check(top["name"] == summary["repository"] and top["version"] == summary["commit"] and
          top["bom-ref"] == "repo-" + summary["commit"] and SHA.fullmatch(summary["commit"]) and
          SHA.fullmatch(summary["tree"]) and top["properties"][0]["value"] == summary["tree"], "wrong subject")
    check(doc["compositions"] == [{"aggregate": "incomplete", "assemblies": [top["bom-ref"]]}],
          "misstated composition coverage")
    refs = {top["bom-ref"]}
    components = {}
    for component in doc["components"]:
        ref = component["bom-ref"]
        check(component["type"] in ("file", "library", "application", "container") and
              label(component["name"]) and label(ref) and ref not in refs, "invalid or duplicate component")
        refs.add(ref)
        components[ref] = component
        for item in component.get("hashes", []):
            lengths = {"SHA-1": 40, "SHA-256": 64, "SHA-384": 96, "SHA-512": 128}
            check(len(item["content"]) == lengths.get(item["alg"]) and
                  re.fullmatch("[0-9a-f]+", item["content"]), "malformed hash")
    graph = {}
    for group in doc["dependencies"]:
        ref, children = group["ref"], group["dependsOn"]
        check(ref in refs and ref not in graph and isinstance(children, list) and
              len(set(children)) == len(children) and set(children) <= refs,
              "invalid dependency")
        graph[ref] = children
    verify_revisions(files, summary, components)
    ledger = source_rows(files, "edges")
    gaps = source_rows(files, "gaps")
    expected, rows, stats, findings, supplement = compile_graph(
        top["bom-ref"], components, ledger, (r[0] for r in gaps))
    check(graph == expected, "dependency adjacency differs from evidence")
    check(files["adjacency.csv"] == table(Inventory.COLUMNS["adjacency"].split(), rows),
          "dependency status differs from evidence")
    verify_accounting(files, summary["coverage"], ledger, gaps, stats, findings)
    check(files.get(DEPENDENCY_EVIDENCE) == supplement, "dependency supplement differs from evidence")
    check(files.get("opinion.md") == opinion(summary["repository"], summary["commit"], summary["tree"],
                                            summary["coverage"]), "opinion differs from evidence")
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
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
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
    incomplete = False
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
        counts = summary["coverage"]
        graph = counts["checks"]["dependencyGraph"]
        current = counts["checks"].get("currentLedgers")
        if counts["tables"]["gaps"] or (current and current["differences"]):
            incomplete = True
            review = (f"Current differences {current['differences']}. Review ledger-diff.csv and "
                      "historical-ledger-diff.csv." if current else "Review ledger-diff.csv.")
            print(f"License ledger review incomplete for {name} at {commit}. "
                  f"{gap_summary(counts)} {review}", file=sys.stderr)
        if not graph["complete"]:
            incomplete = True
            print(f"Dependency graph incomplete for {name} at {commit}. "
                  f"Evidenced {graph['adjacencies']} of {graph['ids']} dependency sets. "
                  f"Reached {graph['reachableComponents']} of {graph['ids'] - 1} components. "
                  f"{graph_summary(graph)} Review adjacency.csv and gaps.csv.", file=sys.stderr)
    if incomplete:
        sys.exit(2)


if __name__ == "__main__":
    try:
        main()
    except (KeyError, IndexError, ValueError, OSError, subprocess.SubprocessError) as err:
        print("Evidence incomplete:", str(err) if isinstance(err, ValueError) else type(err).__name__, file=sys.stderr)
        sys.exit(2)
