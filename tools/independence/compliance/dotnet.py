"""Separate observed restore graphs, tracked lock graphs and static MSBuild inputs."""
from __future__ import annotations

from collections import defaultdict
from pathlib import Path, PurePosixPath
import posixpath
import re
import xml.etree.ElementTree as ET

from graph import observe_dependencies
from model import LEGACY, check, encode, read_local, safe_relative, sha, sri, strict, table


def xml(raw):
    check(b"<!DOCTYPE" not in raw.upper(), "unsupported XML doctype")
    root = ET.fromstring(raw)
    for e in root.iter():
        e.tag = e.tag.rsplit("}", 1)[-1]
    return root


def strip_cr(raw):
    return raw.replace(b"\r\n", b"\n")


def is_input(path):
    p = path.lower()
    return p.endswith((".csproj", ".fsproj", ".vbproj", ".props", ".targets", ".slnx",
                       ".sln", ".rsp", ".proj")) or posixpath.basename(p) in {
        "global.json", "nuget.config", "packages.lock.json", "dotnet-tools.json"
    }


def compare_inputs(report, root):
    states = []
    for path, blob in report.t.files.items():
        if not is_input(path):
            continue
        status = "missing"
        if root is not None:
            try:
                copy = read_local(root, path)
                status = ("exact" if copy == blob else "crlf-only" if strip_cr(copy) == strip_cr(blob)
                          else "different")
            except FileNotFoundError:
                pass
        else:
            status = "not-supplied"
        states.append(status)
        report.add("restore-inputs", path, sha(blob), status)
    result = bool(states) and set(states) <= {"exact", "crlf-only"}
    report.checks["trackedRestoreInputs"] = "matched" if result else "unverified"
    return result


def project_path(project, relative):
    value = relative.replace("\\", "/")
    if value.startswith("$(SubjectRoot)/"):
        return value[len("$(SubjectRoot)/"):]
    return posixpath.normpath(posixpath.join(posixpath.dirname(project), value))


def declared(report):
    refs = defaultdict(dict)
    links = defaultdict(set)
    versions = defaultdict(dict)
    files = report.t.files
    for p, raw in files.items():
        if not p.lower().endswith((".csproj", ".fsproj", ".vbproj", ".props", ".targets", ".nuspec")):
            continue
        root = xml(raw)
        if p.endswith(".nuspec"):
            for dep in root.iter("dependency"):
                report.add("declarations", p, "nuspec-dependency", dep.get("id", ""), dep.get("version", ""))
            continue
        for element in root.iter():
            kind = element.tag
            if kind not in {"PackageReference", "PackageVersion", "ProjectReference", "FrameworkReference",
                            "Reference", "PackageDownload", "GlobalPackageReference", "PackageLicenseExpression"}:
                continue
            name = element.get("Include", element.get("Update", ""))
            value = (element.get("VersionOverride") or element.get("Version") or
                     element.findtext("Version") or (element.text or "").strip())
            if not name and kind != "PackageLicenseExpression":
                continue
            report.add("declarations", p, kind, name, value)
            if LEGACY.search(name):
                report.legacy("declaration", p, name)
            if kind == "PackageVersion":
                versions[p][name.lower()] = value
            elif kind == "PackageReference":
                refs[p][name] = value
            elif kind == "ProjectReference":
                links[p].add(project_path(p, name))

    def nearest(p, filename):
        return next((str(d / filename) for d in PurePosixPath(p).parents if str(d / filename) in files), None)

    central = {}
    for p in files:
        if not p.endswith((".csproj", ".fsproj", ".vbproj")):
            continue
        props = nearest(p, "Directory.Packages.props")
        if props and "$(SubjectRoot)/src/Directory.Packages.props" in report.t.text(props):
            props = "src/Directory.Packages.props"
        central[p] = versions.get(props, {})
        merged = {**refs.get(nearest(p, "Directory.Build.props"), {}), **refs.get(p, {})}
        refs[p] = {key: version or central[p].get(key.lower(), "") for key, version in merged.items()}
    return refs, links, central


def normalized_path(root, value):
    path = Path(value)
    check(path.is_absolute() and ".." not in path.parts, "unexpected restore path")
    return path.absolute().relative_to(root.absolute()).as_posix()


def expected_projects(tree, projects):
    """Read the literal project properties used here. Never evaluate arbitrary build inputs."""
    result = {}
    for project in projects:
        props = next((str(d / "Directory.Build.props") for d in PurePosixPath(project).parents
                      if str(d / "Directory.Build.props") in tree.files), None)
        values = {}
        for path in (props, project):
            if path:
                for group in xml(tree.files[path]).findall("PropertyGroup"):
                    for node in group:
                        if node.tag in {"PackageVersion", "Version", "TargetFramework", "TargetFrameworks"}:
                            value = (node.text or "").strip()
                            if "Condition" in group.attrib or "Condition" in node.attrib or "$" in value:
                                value = ""
                            values[node.tag] = value
        version = values.get("PackageVersion", values.get("Version"))
        targets = values.get("TargetFrameworks", values.get("TargetFramework", ""))
        result[project] = version, set(targets.split(";")) if targets else set()
    return result


def verify_spec(recorded_root, path, entry, refs, links, central, expected):
    """Check each nested restore specification against its own tracked project and versions."""
    project = normalized_path(recorded_root, path)
    check(project in central, "untracked-input")
    restore = entry["restore"]
    check(restore["projectPath"] == path, "nested-project-path-mismatch")
    check(entry["frameworks"] and set(entry["frameworks"]) == set(restore["frameworks"]),
          "restore-framework-mismatch")
    if expected is not None:
        version, frameworks = expected[project]
        check(frameworks == set(entry["frameworks"]), "target-framework-mismatch")
        check(entry.get("version") and (version is None or version == entry["version"]), "project-version-mismatch")
    for tfm, detail in entry["frameworks"].items():
        direct = {k.lower(): item for k, item in detail.get("dependencies", {}).items()
                  if item.get("target") == "Package" and not item.get("autoReferenced")}
        wanted = {k.lower(): v for k, v in refs[project].items()}
        check(set(direct) == set(wanted), "direct-reference-mismatch")
        for name, version in wanted.items():
            check(version and direct[name]["version"] in {version, "[" + version + ", )", "[" + version + "]"},
                  "requested-version-mismatch")
        recorded = {k.lower(): v for k, v in detail.get("centralPackageVersions", {}).items()}
        check(recorded == central[project], "central-version-mismatch")
        paths = restore["frameworks"][tfm].get("projectReferences", {})
        check({normalized_path(recorded_root, p) for p in paths} == links[project], "linked-project-mismatch")
    return project


def load_restore(root, proj, refs, links, central, expected=None, artifacts=None):
    folder = str(PurePosixPath(proj).parent / "obj") + "/"
    try:
        raw_assets = read_local(root, folder + "project.assets.json")
        raw_spec = read_local(root, folder + posixpath.basename(proj) + ".nuget.dgspec.json")
    except FileNotFoundError:
        return None, "missing-assets"
    if artifacts is not None:
        artifacts.append((proj, sha(raw_assets), sha(raw_spec)))
    assets, spec = strict(raw_assets), strict(raw_spec)
    project = assets["project"]
    restore = project["restore"]
    try:
        # A restore may have used a temporary drive alias. Compare only logical paths.
        # Never open a path from generated files or emit the original drive prefix.
        origin = Path(restore["projectPath"])
        recorded_root = origin.parents[len(PurePosixPath(proj).parts) - 1]
        check(normalized_path(recorded_root, restore["projectPath"]) == proj, "wrong-project")
        relocated = recorded_root != root.absolute()
        check(spec["projects"].get(restore["projectPath"]) == project, "restore-spec-mismatch")
        check(not any(i.get("level") == "Error" for i in assets.get("logs", [])), "restore-errors")
        specs = {}
        for path, entry in spec["projects"].items():
            key = verify_spec(recorded_root, path, entry, refs, links, central, expected)
            check(key not in specs, "duplicate-project-spec")
            specs[key] = entry
        linked = set()
        for identity, item in assets["libraries"].items():
            if item["type"] == "project":
                path = project_path(proj, item["msbuildProject"])
                check(path in specs and path != proj, "unknown-project-library")
                check(identity.rsplit("/", 1)[1] == specs[path]["version"], "linked-version-mismatch")
                linked.add(path)
        check(set(specs) == linked | {proj} and all(links[p] <= linked for p in specs), "project-closure-mismatch")
        check(bool(assets["targets"]), "empty-restore-targets")
        check({target.split("/", 1)[0] for target in assets["targets"]} == set(project["frameworks"]),
              "asset-target-mismatch")
        check({key for target in assets["targets"].values() for key in target} == set(assets["libraries"]),
              "asset-library-mismatch")
    except (KeyError, ValueError, IndexError) as err:
        message = str(err)
        return None, message if re.fullmatch("[a-z-]+", message) else "unmatched-restore-input"
    return assets, "matched-relocated-spec" if relocated else "matched-inputs-and-spec"


def nuget_graph(assets, project):
    out = {}
    for tfm, graph in assets["targets"].items():
        fw = tfm.split("/", 1)[0]
        deps = {k.lower(): v for k, v in assets["project"]["frameworks"][fw].get("dependencies", {}).items()}
        projrefs = assets["project"]["restore"]["frameworks"][fw].get("projectReferences", {})
        origin = Path(assets["project"]["restore"]["projectPath"])
        recorded_root = origin.parents[len(PurePosixPath(project).parts) - 1]
        direct_projects = {normalized_path(recorded_root, path).lower() for path in projrefs}
        each, seen = {}, set()
        for key, node in graph.items():
            name, version = key.rsplit("/", 1)
            check(name.lower() not in seen, "ambiguous NuGet target")
            seen.add(name.lower())
            lib = assets["libraries"][key]
            check(lib["type"] in {"package", "project"} and node["type"] == lib["type"], "invalid NuGet target type")
            local = lib["type"] == "project"
            link = project_path(project, lib["msbuildProject"]) if local else ""
            direct = link.lower() in direct_projects if local else name.lower() in deps
            each[name] = {
                "type": "Project" if local else "Direct" if direct else "Transitive",
                "direct": direct, "resolved": version, "dependencies": node.get("dependencies", {}),
                "requested": deps.get(name.lower(), {}).get("version", ""), "contentHash": lib.get("sha512", ""),
                "project": link,
            }
        out[tfm] = each
    return out


class Metadata:
    """Read only named package metadata and the package-relative license when declared."""
    def __init__(self, report, cache, ledger):
        self.report = report
        self.cache = cache
        self.seen = {}
        self.ledger = ledger
        self.tracked = {}
        for path, data in report.t.files.items():
            if not path.endswith(".nuspec"):
                continue
            meta = xml(data).find("metadata")
            if meta is not None and meta.find("license") is not None:
                identity = meta.findtext("id").lower(), meta.findtext("version")
                self.tracked[identity] = path, meta.find("license")
        legacy = report.t.files.get("licenses/legacy-licenses.json", b"[]")
        self.legacy = {(r[0].lower(), r[1]): (r[2], r[4]) for r in strict(legacy)
                       if isinstance(r, list) and len(r) == 5}

    def local_text(self, name, version, filename, raw):
        path = "licenses/packages/" + name + "/" + version + "/" + filename
        blob = self.report.t.files.get(path)
        state = "missing"
        if blob is not None:
            state = ("exact" if blob == raw else "crlf-only" if strip_cr(blob) == strip_cr(raw)
                     else "text-differs")
        self.report.add("license-evidence", name, version, "file", path, state, sha(blob) if blob else "")
        if state in ("missing", "text-differs"):
            self.report.gap("bundled-package-license-review", path, state)

    def lookup(self, name, version, expected=""):
        key = name.lower(), version.lower(), expected
        if key in self.seen:
            return self.seen[key]
        package, ver, _ = key
        decl = value = spec_hash = text_hash = source = lic = ""
        match = "unavailable"
        if self.cache and re.fullmatch(r"[a-z0-9][a-z0-9_.-]*", package) and re.fullmatch(
                r"[0-9][a-z0-9_.+-]*", ver):
            path = f"{package}/{ver}/"
            try:
                raw = read_local(self.cache, path + package + ".nuspec")
                spec = xml(raw).find("metadata")
                check(spec.findtext("id").lower() == package and spec.findtext("version").lower().split("+")[0] == ver,
                      "wrong NuGet metadata identity")
                spec_hash = sha(raw)
                match = "no-expected-hash"
                if expected:
                    actual = strict(read_local(self.cache, path + ".nupkg.metadata"))["contentHash"]
                    match = "matches-contentHash" if actual == expected else "contentHash-mismatch"
                entry = spec.find("license")
                if entry is not None:
                    decl = entry.get("type", "")
                    value = (entry.text or "").strip().replace("\\", "/")
                if decl == "file" and safe_relative(value):
                    try:
                        license_text = read_local(self.cache, path + value)
                        text_hash = sha(license_text)
                        self.local_text(name, version, value, license_text)
                    except FileNotFoundError:
                        self.report.gap("missing-package-license-file", package, version)
                if match != "contentHash-mismatch":
                    lic = value if decl == "expression" else ""
                    source = "nuspec-" + (decl or "legacy") + ("/" + value if decl == "file" else "")
                else:
                    self.report.gap("metadata-hash-disagrees", package, version)
            except FileNotFoundError:
                match = "unavailable"
        row = self.ledger.get((package, version))
        if not lic and not decl and (package, version) in self.tracked:
            path, node = self.tracked[package, version]
            if node.get("type") == "expression":
                lic, source = (node.text or "").strip(), path
                self.report.add("license-evidence", name, version, "nuspec", path, "tracked-metadata",
                                sha(self.report.t.files[path]))
        if not lic and not decl and (package, version) in self.legacy:
            lic, digest = self.legacy[package, version]
            source = "licenses/legacy-licenses.json"
            self.report.add("license-evidence", name, version, "legacy", source, "record-only", digest)
            self.report.gap("legacy-license-review", name, version)
        if not lic and row and row.get("declaration") in {"legacy", "legacy evidence", "expression"} and not decl:
            lic = row["license"]
            source = "repository-ledger-" + row["declaration"]
        if row and lic and row.get("declaration") in {"legacy", "legacy evidence", "expression"} and row["license"] != lic:
            self.report.gap("license-declaration-disagrees", name, version)
        if not lic:
            self.report.gap("license-file-review" if decl == "file" else "nuget-license-unresolved", name, version)
        self.report.add("metadata", name, version, decl, value, spec_hash, text_hash, match)
        self.seen[key] = lic, source
        return lic, source


def dotnet(report, restore_root=None, cache=None):
    refs, links, central = declared(report)
    lock_paths = {str(PurePosixPath(proj).with_name("packages.lock.json")) for proj in central}
    for path in report.t.files:
        if posixpath.basename(path) == "packages.lock.json" and path not in lock_paths:
            report.gap("orphan-nuget-lock", path)
    if not central and not any(path.endswith("dotnet-tools.json") for path in report.t.files):
        return
    expected = expected_projects(report.t, central)
    ledger = {(r["package"].lower(), r["version"]): r for r in report.t.records("licenses/nuget-licenses.csv")}
    meta = Metadata(report, cache, ledger)
    matched = compare_inputs(report, restore_root)
    observed = defaultdict(lambda: [set(), set(), set()])
    artifacts = []
    project_refs = {}
    aliases = defaultdict(set)
    source_complete = True
    for proj in central:
        parsed = xml(report.t.files[proj])
        alias = parsed.findtext(".//PackageId") or parsed.findtext(".//AssemblyName") or PurePosixPath(proj).stem
        aliases[alias.lower()].add(proj)
        project_refs[proj] = report.node("project", posixpath.basename(proj), "", proj, proj, "project",
                                         component_type="application")
        report.edge(proj, report.root, project_refs[proj], "project", proj)
    for proj in central:
        top = project_refs[proj]
        lock = str(PurePosixPath(proj).with_name("packages.lock.json"))
        graphs = {}
        status = "no-restore-root" if restore_root is None else "input-drift"
        if lock in report.t.files:
            locked = strict(report.t.files[lock])
            check(locked["version"] in (1, 2), "unsupported NuGet lockfile")
            graphs = locked["dependencies"]
            status = "tracked-lock"
            targets = {target.split("/", 1)[0] for target in graphs}
            if expected[proj][1] and targets != expected[proj][1]:
                graphs, status = {}, "lock-target-mismatch"
            report.counts["nugetLockfiles"] += 1
        elif matched:
            assets, status = load_restore(restore_root, proj, refs, links, central, expected, artifacts)
            if assets:
                graphs = nuget_graph(assets, proj)
        scope = "src" if proj.startswith("src/") else "auxiliary"
        report.counts[scope + "Projects"] += 1
        report.add("restores", proj, status, len(graphs), sha(encode(graphs)) if graphs else "")
        if not graphs:
            for path in sorted(links[proj]):
                dest = project_refs.get(path, "")
                report.edge(proj, top, dest, "project-reference", path)
                if not dest:
                    report.gap("unresolved-project-reference", proj, path)
            if scope == "src":
                source_complete = False
            report.gap("nuget-graph-unverified", proj, status)
            for name, version in refs[proj].items():
                lic, src = meta.lookup(name, version)
                ref = report.node("nuget", name, version, proj, proj, "declared", "unresolved", lic, src)
                report.edge(proj, top, ref, "requested", name, version)
            continue
        report.counts[scope + "Graphs"] += 1
        matched_project = True
        basis = "nuget-lock" if status == "tracked-lock" else "nuget-restore"
        for target, graph in graphs.items():
            context = proj + "#" + target
            resolved = {}
            directs = {k.lower(): v for k, v in refs[proj].items()}
            direct_links = set(links[proj])
            for name, item in graph.items():
                version = item.get("resolved") or ""
                check(isinstance(version, str), "invalid NuGet version type")
                kind = item["type"].lower()
                if kind == "project":
                    # A referenced assembly may bind to different dependencies in different consumers.
                    # Keep its dependency edges local to this consumer and target.
                    target_proj = item.get("project", "")
                    candidates = aliases.get(name.lower(), set())
                    if not target_proj and len(candidates) == 1:
                        target_proj = next(iter(candidates))
                    if target_proj not in project_refs:
                        report.gap("ambiguous-project-link", context, name)
                        matched_project = False
                    direct = target_proj in links[proj]
                    ref = report.node("local-project", name, version, context, target_proj or lock,
                                      "direct" if direct else "transitive")
                    if target_proj in project_refs:
                        observe_dependencies(report, ref, basis)
                    if direct:
                        report.edge(context, top, ref, "project-reference", target_proj)
                        direct_links.discard(target_proj)
                else:
                    check(kind in {"direct", "transitive", "centraltransitive"}, "unhandled NuGet lock type")
                    if not version:
                        report.gap("missing-nuget-version", context, name)
                        matched_project = False
                    hash_value = item.get("contentHash", "")
                    lic, src = meta.lookup(name, version, hash_value)
                    direct = kind == "direct"
                    relation = "direct" if direct else "transitive"
                    ref = report.node("nuget", name, version, context, lock if status == "tracked-lock" else proj,
                                      relation, kind, lic, src, sri("sha512-" + hash_value) if hash_value else "")
                    observe_dependencies(report, ref, basis)
                    report.counts["nuget" + relation.title() + "Occurrences"] += 1
                    if scope == "src":
                        record = observed[name.lower(), version]
                        record[0].add(name)
                        record[1].add(relation)
                        record[2].add(proj)
                    if direct:
                        requested = item.get("requested", "")
                        report.edge(context, top, ref, "nuget-direct", name, requested)
                        wanted = directs.pop(name.lower(), None)
                        if status == "tracked-lock" and (wanted is None or (wanted and requested not in
                                {wanted, "[" + wanted + ", )", "[" + wanted + "]"})):
                            report.gap("nuget-lock-request-drift", context, name)
                            matched_project = False
                check(name.lower() not in resolved, "ambiguous NuGet target")
                resolved[name.lower()] = ref
            for missing in sorted(directs):
                report.gap("missing-direct-nuget", context, missing)
                report.edge(context, top, "", "nuget-direct", missing, directs[missing])
            for missing in sorted(direct_links):
                report.gap("missing-project-link", context, missing)
                report.edge(context, top, "", "project-reference", missing)
            if directs or direct_links:
                matched_project = False
            for name, item in graph.items():
                for child, value in item.get("dependencies", {}).items():
                    dest = resolved.get(child.lower(), "")
                    report.edge(context, resolved[name.lower()], dest, "nuget-dependency", child, value)
                    if not dest:
                        report.gap("missing-nuget-edge", context, child)
                        matched_project = False
                    if LEGACY.search(child):
                        report.legacy("nuget-edge", context, child)
        if matched_project:
            observe_dependencies(report, top, basis)
        elif scope == "src":
            source_complete = False

    if artifacts:
        report.extra["restore-artifacts.csv"] = table("project assets_sha256 spec_sha256".split(), artifacts)
    report.checks["srcNuGet"] = "observed" if source_complete else "incomplete"
    for name, version in observed:
        if name == "finbuckle.multitenant" and version not in report.t.text("THIRD-PARTY-NOTICES.md"):
            report.gap("finbuckle-binary-version-not-in-notice", "THIRD-PARTY-NOTICES.md", version)
    report.counts["srcPackageIdentities"] = len(observed)
    report.counts["nugetLedgerEntries"] = len(ledger)
    if source_complete and ledger:
        for name, version in observed.keys() - ledger.keys():
            report.add("ledger-diff", "nuget", "absent-from-ledger", "src", name, version, "")
        for name, version in ledger.keys() - observed.keys():
            report.add("ledger-diff", "nuget", "outside-observed-graph", "src", name, version, "")
    if observed:
        details = {(r[0].lower(), r[1]): r[2:] for r in report.rows["metadata"]}
        rows = []
        for (_, version), (names, relations, projects) in observed.items():
            name = sorted(names)[0]
            values = details[name.lower(), version]
            rows.append((name, version, *values, ",".join(sorted(relations)), ",".join(sorted(projects))))
        report.extra["nuget-observed.csv"] = table(
            "package version declaration license_or_path nuspec_sha256 license_sha256 hash_comparison relationship projects".split(),
            rows)
    for path, raw in report.t.files.items():
        if path.endswith("dotnet-tools.json"):
            for name, value in strict(raw)["tools"].items():
                ver = value["version"]
                lic, source = meta.lookup(name, ver)
                ref = report.node("nuget", name, ver, path, path, "tool", "manifest", lic, source)
                report.edge(path, report.root, ref, "dotnet-tool", name, ver)
                report.add("declarations", path, "dotnet-tool", name, ver)
                report.gap("tool-transitives-unverified", path, name)
