"""Compile observed edges and explicit dependency evidence into a conservative SBOM."""
from __future__ import annotations

from collections import Counter, defaultdict, deque
import re

from model import Report, SHA, check, encode, sha

DEPENDENCY_EVIDENCE = "dependency-evidence.json"
SOURCES = {
    "npm-lock-root": {"npm-manifest"},
    "empty-npm-manifest": {"npm-manifest"},
    "npm-lock-package": {"npm"},
    "nuget-lock": {"project", "local-project", "nuget"},
    "nuget-restore": {"project", "local-project", "nuget"},
    "local-package-manifest": {"nuget"},
    "cli-runtime-manifest": {"nuget"},
    "file-payload": {"file"},
}


def observe_dependencies(report, ref, source):
    """The collector inspected this occurrence's dependency set in the named input."""
    report.components[ref]["properties"].append({"name": "ghayl:dependency-source", "value": source})


def label(value):
    return isinstance(value, str) and bool(value.strip()) and value == value.strip() and value.isprintable()


def graph_input(component):
    props = {p["name"]: p["value"] for p in component["properties"]}
    check(len(props) == len(component["properties"]), "ambiguous dependency evidence")
    source = props.get("ghayl:dependency-source", "")
    if source:
        check(props["ghayl:ecosystem"] in SOURCES.get(source, ()), "unexpected dependency evidence")
    version = component.get("version")
    valid = label(version) and version.upper() not in {"UNKNOWN", "NONE", "UNVERIFIED", "NOASSERTION", "LATEST", "*"}
    if props["ghayl:ecosystem"] in {"npm", "nuget"} and source:
        valid = valid and bool(re.fullmatch(r"\d+(?:\.\d+){1,3}(?:[-+][0-9A-Za-z.+-]+)?", version))
    return source, valid


def predecessors(root, graph):
    """One shortest path per reachable occurrence, with stable tie breaking even in cycles."""
    pending, via = deque([root]), {root: None}
    while pending:
        ref = pending.popleft()
        for child in sorted(graph.get(ref, ())):
            if child not in via:
                via[child] = ref
                pending.append(child)
    return via


def dependency_evidence(root, partial, observed, serialized, disconnected):
    """Partition all occurrences by reachability, keeping incomplete sets separate from the SBOM."""
    return encode({
        "schema": "ghayl.compliance.dependency-evidence.v1",
        "root": root,
        "scope": "Observed paths only. Every incomplete set may have other targets. See edges.csv for requests.",
        "incompleteSets": partial,
        "rootReachability": {
            "sbom": sorted(serialized - {root}),
            # Follow predecessors until reaching the root or an occurrence reachable in CycloneDX.
            "additionalVia": {ref: observed[ref] for ref in observed.keys() - serialized},
            "unreachable": disconnected,
        },
    }, pretty=True)


def compile_graph(root, components, edges, gaps):
    """Keep partial edges in the ledger. A partial set must never look like a complete adjacency."""
    ids = set(components) | {root}
    links, unresolved = defaultdict(set), Counter()
    requests = defaultdict(Counter)
    for _, parent, child, relation, _, _ in edges:
        check(parent in ids and (not child or child in ids), "edge outside component inventory")
        check(label(relation), "missing edge relation")
        if child:
            links[parent].add(child)
        else:
            unresolved[parent] += 1
            requests[relation][parent] += 1

    graph, records, partial = {}, [], []
    incomplete = {"orphan-npm-lock", "orphan-nuget-lock", "dynamic-docker-base",
                  "python-requirement-unparsed", "unparsed-go-request"}
    root_known = bool(components) and not incomplete.intersection(gaps)
    for ref in sorted(ids):
        if ref == root:
            basis = "source-inventory" if root_known else ""
            missing_version = False
        else:
            basis, valid = graph_input(components[ref])
            missing_version = not valid
        children = links.get(ref, set())
        if missing_version:
            state = "missing-version"
        elif unresolved[ref]:
            state = "unresolved"
        elif not basis:
            state = "unverified"
        else:
            state = "observed" if children else "leaf"
            graph[ref] = sorted(children)
        if ref not in graph:
            missing = {rel: counts[ref] for rel, counts in requests.items() if ref in counts}
            entry = {"ref": ref, "status": state, "basis": basis, "unresolvedByRelation": missing}
            if children:  # An empty array would suggest that an unverified occurrence is a leaf.
                entry["knownTargets"] = sorted(children)
            partial.append(entry)
        records.append((ref, state, basis, len(children), unresolved[ref]))

    # A parent can have many absent targets. A missing set can also have no requests.
    findings = [("dependency-" + state, ref, "") for ref, state, *_ in records if ref not in graph]
    if not components:
        findings.append(("empty-dependency-scope", root, ""))
    observed = predecessors(root, links)
    disconnected = sorted(components.keys() - observed.keys())
    for ref in disconnected:
        findings.append(("disconnected-component", ref, components[ref]["name"]))
    visited = predecessors(root, graph).keys()
    stats = {
        "complete": bool(components) and set(graph) == ids == visited,
        "states": dict(Counter(row[1] for row in records)),
        "ids": len(ids), "adjacencies": len(graph), "missingAdjacencies": len(ids) - len(graph),
        "unresolvedRequests": sum(unresolved.values()), "unresolvedParents": len(unresolved),
        "unresolvedByRelation": {rel: {"requests": sum(parents.values()), "parents": len(parents)}
                                 for rel, parents in requests.items()},
        "observedEdges": sum(map(len, links.values())), "serializedEdges": sum(map(len, graph.values())),
        "observedReachableComponents": len(observed) - 1, "reachableComponents": len(visited) - 1,
    }
    evidence = dependency_evidence(root, partial, observed, visited, disconnected)
    return graph, records, stats, findings, evidence


class Inventory(Report):
    """Retain the raw occurrence model and require evidence before serializing adjacency."""
    COLUMNS = {**Report.COLUMNS, "adjacency": "ref status basis observed_children unresolved_requests",
               "gap-stages": Report.COLUMNS["gaps"] + " stage"}

    def close_stage(self, stage):
        """Keep one stage attribution per emitted gap, including identical occurrences."""
        staged = self.rows["gap-stages"]
        staged.extend((*row, stage) for row in self.rows["gaps"][len(staged):])

    def node(self, kind, name, version, context, loc, rel, flags="", lic="", source="", digest="",
             component_type="library"):
        revision = ""
        if version is None:
            version = ""
        check(isinstance(version, str), "invalid component version type")
        if kind == "file":
            check(re.fullmatch(r"sha256:[0-9a-f]{64}", digest), "file revision requires SHA-256")
            if rel == "tracked":
                check(loc in self.t.files and digest == "sha256:" + sha(self.t.files[loc]),
                      "file revision differs from Git contents")
            version = digest
        elif kind in {"project", "npm-manifest", "local-project"} and loc in self.t.files and (
                loc.endswith((".csproj", ".fsproj", ".vbproj")) or loc.split("/")[-1] == "package.json"):
            check(SHA.fullmatch(self.t.commit), "invalid local source revision")
            revision = self.t.commit
            version = version or revision
        ref = super().node(kind, name, version, context, loc, rel, flags, lic, source, digest, component_type)
        if rel == "declared":
            # The request remains visible in the ledger without asserting a resolved package URL.
            self.components[ref].pop("purl", None)
        if revision:
            self.components[ref]["properties"].append({"name": "ghayl:source-commit", "value": revision})
        if kind == "file":
            # These records identify byte payloads. Dependencies belong to their consuming projects
            # and package manifests. Do not call an uninspected archive or opaque payload a leaf.
            tracked = rel == "tracked" and flags in {"font", "image", "generated", "vendored"}
            inline = rel == "inline" and flags.startswith("image/") and not any(
                code == "opaque-inline-content" and path == loc for code, path, _ in self.rows["gaps"])
            if tracked or inline or rel in {"locally-packed", "packaged"}:
                observe_dependencies(self, ref, "file-payload")
        return ref

    def finalize(self):
        tracked = {row[5]: row[0] for row in self.rows["licenses"] if row[1] == "file" and row[6] == "tracked"}
        for row in self.rows["licenses"]:
            if row[1] == "file" and row[6] == "inline" and row[4] in tracked:
                self.edge(row[4], tracked[row[4]], row[0], "embedded-payload", row[5])
        graph, records, stats, findings, evidence = compile_graph(
            self.root, self.components, self.rows["edges"], (row[0] for row in self.rows["gaps"]))
        self.graph = graph
        self.extra[DEPENDENCY_EVIDENCE] = evidence
        self.rows["adjacency"] = records
        self.checks["dependencyGraph"] = stats
        self.rows["gaps"].extend(findings)

    def bom(self):
        doc = super().bom()
        doc["dependencies"] = [{"ref": ref, "dependsOn": children} for ref, children in self.graph.items()]
        return doc
