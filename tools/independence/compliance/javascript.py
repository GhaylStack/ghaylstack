"""Lockfile v2/v3 occurrences. Resolve from the consumer, keeping nested copies and peers distinct."""
from __future__ import annotations

import posixpath
import re
from urllib.parse import urlsplit

from graph import observe_dependencies
from model import LEGACY, check, safe_relative, sha, sri, strict, table

GROUPS = ("dependencies", "devDependencies", "optionalDependencies", "peerDependencies")


def resolve(packages, loc, name, peer=False):
    """Search the directories containing installed packages, including scoped directories."""
    parent = loc.split("node_modules/")
    if loc and peer:
        parent.pop()
    while parent:
        path = "node_modules/".join(parent).strip("/")
        candidate = (path + "/" if path else "") + "node_modules/" + name
        if candidate in packages:
            return candidate
        parent.pop()
    return ""


def safe_requirement(value):
    if any(x in value for x in (":", "//", "\\")):
        if value.startswith("npm:") and re.fullmatch(r"npm:[@\w./~*^+-]+", value):
            return value
        return "source-reference-sha256-" + sha(value.encode())
    return value


def links(record):
    for group in GROUPS:
        for name, requirement in record.get(group, {}).items():
            if (group == "dependencies" and name in record.get("optionalDependencies", {})):
                continue
            optional = group == "optionalDependencies" or (group == "peerDependencies" and
                         record.get("peerDependenciesMeta", {}).get(name, {}).get("optional", False))
            yield group, name, requirement, optional


def plugins(report, packages, directory):
    path = posixpath.join(directory, "app.config.ts")
    lines = report.t.text(path).splitlines()
    scanning = False
    for no, line in enumerate(lines, 1):
        if re.match(r"^\s*plugins:\s*\[", line):
            scanning = True
        if not scanning:
            continue
        if line.startswith("  ],"):
            break
        for package in re.findall(r"""["']((?:expo-[a-z-]+|@[\w-]+/[\w.-]+|\./plugins/[\w.-]+))["']""", line):
            condition = "conditional" if "process.env" in line else "configured"
            target = resolve(packages, "", package)
            version = packages.get(target, {}).get("version", "") if target else ""
            if package.startswith("./"):
                local = posixpath.normpath(posixpath.join(directory, package))
                version = sha(report.t.files[local]) if local in report.t.files else ""
                report.gap("mobile-local-plugin-review", path, local)
            if not version:
                report.gap("mobile-plugin-unresolved", path, package)
            report.add("mobile-plugins", path, no, package, condition, version)
    if lines:
        report.gap("mobile-generated-native-unverified", path, "Android/iOS")


def npm(report):
    records = report.t.records("licenses/npm-licenses.csv")
    ledger = {(x["app"], x["package"], x["version"], x["lock_path"]):
              (x["license"], x["direct"], x["dev_only"]) for x in records}
    observed = {}
    rows = []
    for path in report.t.files:
        if posixpath.basename(path) != "package.json":
            continue
        directory = posixpath.dirname(path)
        app = posixpath.basename(directory) or "root"
        manifest = strict(report.t.files[path])
        for group, name, req, _ in links(manifest):
            report.add("declarations", path, group, name, safe_requirement(req))
            if LEGACY.search(name + " " + req):
                report.legacy("npm-declaration", path, name)
        lock = posixpath.join(directory, "package-lock.json")
        top = report.node("npm-manifest", manifest.get("name", app), manifest.get("version", ""), path,
                          path, "project", lic=manifest.get("license", ""), source=path, component_type="application")
        report.edge(path, report.root, top, "npm-manifest", path)
        if lock not in report.t.files:
            if list(links(manifest)):
                report.gap("missing-npm-lock", path)
            else:
                report.counts["emptyNpmManifestsWithoutLock"] += 1
                if manifest.get("workspaces"):
                    report.gap("npm-workspaces-unverified", path)
                else:
                    observe_dependencies(report, top, "empty-npm-manifest")
            continue
        body = strict(report.t.files[lock])
        check(body["lockfileVersion"] in (2, 3), "unsupported npm lockfile")
        packages = body["packages"]
        check("" in packages, "missing lock root")
        report.counts["npmLocks"] += 1
        matched = True
        for key in ("name", "version"):
            if packages[""].get(key) != manifest.get(key) or (key in body and body[key] != manifest.get(key)):
                report.gap("npm-manifest-lock-drift", lock, key)
                matched = False
        for group in (*GROUPS, "peerDependenciesMeta", "workspaces"):
            if packages[""].get(group, {}) != manifest.get(group, {}):
                report.gap("npm-manifest-lock-drift", lock, group)
                matched = False
        if manifest.get("workspaces"):
            report.gap("npm-workspaces-unverified", path)
            matched = False
        if matched:
            observe_dependencies(report, top, "npm-lock-root")
        plugins(report, packages, directory)
        direct = {resolve(packages, "", name) for _, name, _, _ in links(manifest)}
        refs = {"": top}
        for loc, item in packages.items():
            if not loc:
                continue
            check(safe_relative(loc) and loc.startswith("node_modules/") and not item.get("link"),
                  "workspace or linked npm package needs explicit handling")
            install = loc.rsplit("node_modules/", 1)[-1]
            name = item.get("name") or install
            version = item.get("version", "")
            lic = item.get("license", "")
            if not isinstance(lic, str):
                lic = ""
            rel = "direct" if loc in direct else "transitive"
            flags = ",".join(k for k in ("dev", "optional", "devOptional", "peer", "inBundle", "hasInstallScript")
                             if item.get(k))
            if install != name:
                flags += ",alias=" + install
            if LEGACY.search(install + " " + item.get("resolved", "")):
                report.legacy("npm-lock-" + rel, lock, loc)
            if not lic:
                report.gap("missing-npm-license", lock, loc)
            if not version:
                report.gap("missing-npm-version", lock, loc)
            digest = sri(item.get("integrity", ""))
            if not digest:
                if item.get("inBundle"):
                    report.counts["npmBundledWithoutOwnHash"] += 1
                else:
                    report.gap("missing-npm-integrity", lock, loc)
            host = urlsplit(item.get("resolved", "")).hostname
            if host and host != "registry.npmjs.org":
                report.gap("npm-nondefault-source", lock, loc)
            refs[loc] = report.node("npm", name, version, lock, loc, rel, flags, lic, "npm-lock", digest)
            observe_dependencies(report, refs[loc], "npm-lock-package")
            key = (app, name, version, loc)
            evidence = (lic, str(int(loc in direct)), str(int(bool(item.get("dev")))))
            observed[key] = evidence
            rows.append((app, name, version, lic, loc, *evidence[1:], flags, digest))
            report.counts["npm" + rel.title() + "Occurrences"] += 1
        for loc, item in packages.items():
            for group, name, req, optional in links(item):
                dest = resolve(packages, loc, name, peer=group == "peerDependencies")
                report.edge(lock, refs[loc], refs[dest] if dest else "", group + ("-optional" if optional else ""),
                            name, safe_requirement(req))
                if not dest:
                    if optional:
                        report.counts["absentOptionalNpmEdges"] += 1
                    else:
                        report.gap("missing-npm-edge", lock, loc + " -> " + name)
                if LEGACY.search(name + " " + req):
                    report.legacy("npm-edge", lock, name)

    for path in report.t.files:
        if posixpath.basename(path) == "package-lock.json":
            if posixpath.join(posixpath.dirname(path), "package.json") not in report.t.files:
                report.gap("orphan-npm-lock", path)
    report.counts["npmLedgerEntries"] = len(records)
    if ledger:
        if len(ledger) != len(records):
            report.gap("duplicate-npm-ledger-entry", "licenses/npm-licenses.csv")
        for k in observed.keys() | ledger.keys():
            if k not in ledger:
                finding = "absent-from-ledger"
            elif k not in observed:
                finding = "outside-observed-graph"
            elif observed[k] != ledger[k]:
                finding = "license-or-flags-differ"
            else:
                continue
            report.add("ledger-diff", "npm", finding, *k)
    if rows:
        report.extra["npm-observed.csv"] = table(
            "app package version license lock_path direct dev_only flags integrity".split(), rows)
