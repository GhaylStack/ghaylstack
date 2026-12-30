"""Optional offline inspection of the two locally packed, manifest-bound NuGet artifacts."""
from __future__ import annotations

from collections import Counter
from io import BytesIO
import posixpath
from stat import S_ISLNK
from urllib.parse import unquote
from zipfile import ZipFile

from dotnet import strip_cr, xml
from graph import observe_dependencies
from model import LEGACY, MAIN, check, read_local, safe_relative, sha, strict, table

CLI = "GhaylStack.CLI"
TEMPLATE = "GhaylStack.NET.StarterKit"


def members(raw):
    """Read archive members into memory under explicit size limits. Do not extract or run them."""
    files = {}
    names = set()
    with ZipFile(BytesIO(raw)) as archive:
        entries = archive.infolist()
        check(len(entries) <= 15_000 and sum(x.file_size for x in entries) <= 160_000_000,
              "archive inventory limit")
        for member in entries:
            path = unquote(member.filename, errors="strict")
            check(safe_relative(path) and path.casefold() not in names and member.file_size <= 32_000_000
                  and not S_ISLNK(member.external_attr >> 16), "unsafe, duplicate or oversized archive member")
            names.add(path.casefold())
            files[path] = archive.read(member)
    return files


def compare(data, source):
    if data == source:
        return "exact"
    if b"\0" not in source[:8192] and strip_cr(data) == strip_cr(source):
        return "crlf-only"
    return "different"


def cli_graph(report, files, bundle, package_ref, package_version, runtime, cache):
    manifests = [k for k in files if k.endswith("/" + CLI + ".deps.json")]
    check(len(manifests) == 1, "expected one CLI runtime manifest")
    path = manifests[0]
    context = bundle + "!/" + path
    data = strict(files[path])
    target = data["runtimeTarget"]["name"]
    graph = data["targets"][target]
    check([identity for identity in graph if identity.rsplit("/", 1)[0] == CLI] == [CLI + "/" + package_version],
          "CLI runtime identity differs from package")
    check(set(data["libraries"]) == set(graph), "CLI runtime libraries differ from target")
    refs, physical = {}, {}
    for identity, item in graph.items():
        name, ver = identity.rsplit("/", 1)
        if name == CLI:
            ref = package_ref
        else:
            found = [row for row in report.rows["licenses"] if row[1] == "nuget" and row[2] == name
                     and row[3] == ver and row[4].startswith("src/Tools/CLI/") and row[6] in {"direct", "transitive"}]
            lic = found[0][8] if found else ""
            origin = found[0][9] if found else ""
            if not found:
                report.gap("cli-runtime-without-restore-match", path, name)
            ref = report.node("nuget", name, ver, context, identity, "packaged", "runtime", lic, origin)
            observe_dependencies(report, ref, "cli-runtime-manifest")
            license_path = "licenses/" + name.lower() + ".LICENSE"
            notice_status = "separate-notice-missing"
            if license_path in files:
                notice_status = "notice-present"
                if cache and found:
                    # Compare only the named package's declared rights holders, without exporting personal data.
                    metadata_path = name.lower() + "/" + ver + "/" + name.lower() + ".nuspec"
                    try:
                        metadata = xml(read_local(cache, metadata_path)).find("metadata")
                        holders = (metadata.findtext("copyright") or "").split(",")
                        text = files[license_path].decode("utf-8-sig", "replace").lower()
                        if any(h.strip().lower() not in text for h in holders if h.strip()):
                            notice_status = "metadata-and-notice-wording-differ"
                    except FileNotFoundError:
                        notice_status = "metadata-unavailable"
            if notice_status != "notice-present":
                report.gap("cli-notice-review", name, notice_status)
            report.add("license-evidence", name, ver, "cli", license_path, notice_status,
                       sha(files[license_path]) if license_path in files else "")
        refs[identity] = ref
        for kind in ("runtime", "resources", "native"):
            for key, value in item.get(kind, {}).items():
                name = posixpath.basename(key)
                locale = value.get("locale", "")
                member = posixpath.join(posixpath.dirname(path), locale, name)
                check(member in files and member not in physical, "runtime asset missing or ambiguous")
                physical[member] = identity
                binary = report.node("file", name, "", bundle, member, "packaged", kind,
                                     digest="sha256:" + sha(files[member]), component_type="file")
                report.edge(bundle, ref, binary, "runtime-file", member)
    for identity, item in graph.items():
        for name, version in item.get("dependencies", {}).items():
            child = name + "/" + version
            check(child in refs, "unresolved packaged CLI dependency")
            report.edge(context, refs[identity], refs[child], "runtime", name, version)
            runtime.append((bundle, identity, child))
    check({name for name in files if name.endswith(".dll")} == set(physical), "unmapped CLI runtime binary")
    return physical


def packages(report, directory, cache):
    check(report.t.name == MAIN, "local artifact verification only applies to the primary repository")
    raw_manifest = read_local(directory, "manifest.json")
    payload = strict(raw_manifest)
    check(payload["subject"] == report.t.commit and payload["tree"] == report.t.tree, "wrong package subject")
    check(sha(read_local(directory, "build.log")) == payload["logs"], "wrong build log digest")
    check(len(payload["packages"]) == 2, "expected a local CLI and template pair")
    inventory, runtime = [], []
    recorded = {}
    for entry in payload["packages"]:
        bundle = entry["name"]
        check(safe_relative(bundle) and "/" not in bundle and bundle.endswith(".nupkg"), "invalid package name")
        data = read_local(directory, bundle)
        check(len(data) == entry["size"] and sha(data) == entry["sha256"], "wrong package digest")
        files = members(data)
        specs = [path for path in files if path.endswith(".nuspec") and "/" not in path]
        check(len(specs) == 1, "missing unique NuGet manifest")
        metadata = xml(files[specs[0]]).find("metadata")
        name, version = metadata.findtext("id"), metadata.findtext("version")
        check(name in (TEMPLATE, CLI) and name not in recorded and bundle == name + "." + version + ".nupkg",
              "wrong package identity")
        check(metadata.find("repository").get("commit") == report.t.commit, "unbound package revision")
        check(metadata.find("license").get("type") == "expression", "unexpected license declaration")
        lic = metadata.findtext("license")
        if lic != "MIT":
            report.gap("unexpected-package-license", bundle, lic)
        ref = report.node("nuget", name, version, bundle, specs[0], "locally-packed", lic=lic,
                          source=specs[0], component_type="application")
        archive = report.node("file", bundle, "", bundle, bundle, "locally-packed", digest="sha256:" + sha(data),
                              component_type="file")
        report.edge(bundle, report.root, ref, "locally-packed", name, version)
        report.edge(bundle, ref, archive, "container-file", bundle)
        physical = {}
        if name == TEMPLATE:
            paths = set(report.t.text("templates/content-files.txt").splitlines())
            actual = {p.removeprefix("content/") for p in files if p.startswith("content/")}
            check(paths and paths == actual, "wrong template allowlist")
            check({"LICENSE", "NOTICE", "THIRD-PARTY-NOTICES.md"} <= actual, "missing template attribution")
            sources = {"content/" + path: path for path in actual}
            sources["README.md"] = "templates/README.md"
        else:
            check("LICENSE" in files, "missing CLI license")
            sources = {"LICENSE": "LICENSE", "README.md": "src/Tools/CLI/README.md"}
            for path in report.t.files:
                if path.startswith("src/Tools/CLI/") and path.endswith(".LICENSE"):
                    sources["licenses/" + posixpath.basename(path)] = path
            physical = cli_graph(report, files, bundle, ref, version, runtime, cache)
        requested = metadata.findall(".//dependency")
        if requested:
            for item in requested:
                dependency, requirement = item.get("id", ""), item.get("version", "")
                report.add("declarations", bundle, "nuspec-dependency", dependency, requirement)
                report.edge(bundle, ref, "", "nuspec-dependency", dependency, requirement)
                report.gap("unverified-package-dependencies", bundle, dependency)
        else:
            observe_dependencies(report, ref, "local-package-manifest")
        sources["icon.png"] = ".template.config/icon.png"
        check(sources.keys() <= files.keys(), "missing packaged license or documentation")
        states = Counter()
        for path, member in files.items():
            source = sources.get(path, "")
            status = "package-metadata"
            if source:
                status = compare(member, report.t.files[source])
                if status == "different":
                    report.gap("archive-source-difference", bundle, path)
                if path.startswith("content/"):
                    states["template-content." + status] += 1
            elif path in physical:
                status = "runtime-manifest"
            elif path.endswith(".pdb"):
                status = "symbols"
            elif path.endswith((".dll", ".exe", ".zip", ".nupkg", ".tgz")):
                report.gap("unmatched-package-payload", bundle, path)
            if LEGACY.search(path):
                report.legacy("archive-path", bundle, path)
            states[status] += 1
            inventory.append((bundle, path, len(member), sha(member), source, status, physical.get(path, "")))
        recorded[name] = {"name": bundle, "bytes": len(data), "sha256": sha(data), "entries": len(files),
                          "manifestLicense": lic, "coverage": dict(states)}
    report.extra["archive-members.csv"] = table("archive member bytes sha256 source status runtime".split(), inventory)
    report.extra["cli-dependencies.csv"] = table("archive consumer provider".split(), runtime)
    report.checks["localPackages"] = {"inputManifestSha256": sha(raw_manifest), "artifacts": recorded}
