"""Offline compliance records for a single immutable Git tree. Python 3.11+."""
from __future__ import annotations

import base64
from collections import Counter, defaultdict
import csv
from dataclasses import dataclass
import hashlib
import io
import json
import os
from pathlib import Path
import re
import subprocess
from urllib.parse import quote


MAIN = "GhaylStack/ghaylstack"
BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
NAMES = frozenset(["ghaylstack", ".github", "GhaylStack.github.io"] + [
    "ghayl-" + name for name in "ai assets docs fleet flow frames geo insight pilot projects shield studio".split()
])
SHA = re.compile(r"[a-f0-9]{40}")
LEGACY = re.compile(r"(?i)full[._\-/ ]*stack[._\-/ ]*hero|(?<![a-z0-9])fsh(?![a-z0-9])")
# Only emit unambiguous SPDX identifiers as license.id. Keep other publisher text verbatim as names.
SIMPLE = set(("MIT ISC Apache-2.0 BSD-2-Clause BSD-3-Clause PostgreSQL OFL-1.1 MPL-2.0 "
              "BlueOak-1.0.0 0BSD Unlicense CC-BY-4.0 CC0-1.0 Python-2.0 Zlib").split())


def check(ok, message):
    if not ok:
        raise ValueError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def strict(raw):
    def pairs(items):
        out = {}
        for k, v in items:
            check(k not in out, "duplicate JSON key")
            out[k] = v
        return out

    def invalid(s):
        raise ValueError("non-finite number")

    return json.loads(raw, object_pairs_hook=pairs, parse_constant=invalid)


def encode(obj, pretty=False):
    return (json.dumps(obj, sort_keys=True, ensure_ascii=False, allow_nan=False,
                       indent=2 if pretty else None, separators=None if pretty else (",", ":")) + "\n").encode()


def cell(value):
    text = str(value)
    check(not re.search(r"(?i)(?:[a-z]:[\\/](?:users|windows|home)|^/(?:home|users)/[^/]+/|https?://[^/\s]*@)", text),
          "local path or URL user information in a report field")
    check("\x00" not in text, "NUL in field")
    return text


def table(headers, rows):
    # Treat identifiers that resemble formulas as text, including scoped npm names.
    buf = io.StringIO(newline="")
    writer = csv.writer(buf, lineterminator="\n")
    writer.writerow(headers)
    for row in sorted([tuple(map(cell, values)) for values in rows]):
        check(len(headers) == len(row), "wrong column count")
        writer.writerow(["'" + x if (x.lstrip().startswith(("=", "+", "-", "@"))
                                      and not re.fullmatch(r"@[\w.-]+/[\w.-]+", x)) else x for x in row])
    return buf.getvalue().encode()


def safe_relative(s):
    return (isinstance(s, str) and bool(s) and not any(c in s for c in "\\:\n\r\t")
            and all(part not in ("", ".", "..") for part in s.split("/")))


def _windows_volume(root):
    """Use extended syntax only for absolute paths on local drive letters."""
    check(root.is_absolute() and re.fullmatch(r"(?:\\\\\?\\)?[A-Za-z]:", root.drive)
          and ".." not in root.parts, "expected an absolute local drive")
    if len(root.drive) == 2:
        return type(root)("\\\\?\\" + str(root))
    return root


def read_local(root, relative):
    check(safe_relative(relative), "unsafe relative path")
    # An ordinary Windows open can report a present restore file as missing at MAX_PATH.
    # Resolve and open in the same namespace, including when a link targets a different drive.
    if os.name == "nt":
        root = _windows_volume(Path(os.path.abspath(root)))
    base = root.resolve(strict=True)
    path = (base / relative).resolve(strict=True)
    check(path.is_relative_to(base), "external linked file")
    return path.read_bytes()


def read_pins(file):
    pins = strict(file.read_bytes())
    repos = {}
    for item in pins:
        name = item["repository_full_name"]
        check(item["visibility"] == "public" and name in {"GhaylStack/" + r for r in NAMES},
              "non-public or out-of-scope repository")
        check(name not in repos and SHA.fullmatch(item["commit"]), "duplicate repository or invalid commit")
        repos[name] = item["commit"]
    check(len(repos) == len(NAMES) and repos[MAIN] == BASE, "wrong baseline or public repository set")
    return repos


def git(repo, *args, data=None):
    # Local objects only. Do not consult refs, checkout filters, replace refs or lazy object fetches.
    env = dict(os.environ, GIT_NO_REPLACE_OBJECTS="1", GIT_NO_LAZY_FETCH="1", GIT_TERMINAL_PROMPT="0",
               GIT_ALLOW_PROTOCOL="")
    return subprocess.run(["git", "-C", str(repo), *args], env=env, input=data, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, check=True, timeout=150).stdout


@dataclass
class Tree:
    name: str
    commit: str
    tree: str
    entries: dict
    files: dict

    @classmethod
    def load(cls, repo, name, commit):
        check(SHA.fullmatch(commit), "a full lowercase commit SHA is required")
        check(git(repo, "cat-file", "-t", commit) == b"commit\n", "expected commit object")
        tree = git(repo, "rev-parse", commit + "^{tree}").decode().strip()
        entries = {}
        raw = git(repo, "ls-tree", "-r", "-z", tree)
        for line in raw.rstrip(b"\0").split(b"\0"):
            head, namebytes = line.split(b"\t", 1)
            mode, kind, oid = head.decode().split()
            path = namebytes.decode()
            check(kind == "blob" and mode in ("100644", "100755") and safe_relative(path),
                  "submodule, symlink or unsupported Git path requires explicit review")
            entries[path] = (mode, oid)
        unique = sorted({oid for mode, oid in entries.values()})
        stream = io.BytesIO(git(repo, "cat-file", "--batch", data=("\n".join(unique) + "\n").encode()))
        blobs = {}
        for oid in unique:
            key, kind, size = stream.readline().decode().split()
            check(key == oid and kind == "blob", "missing blob")
            blob = stream.read(int(size))
            check(stream.read(1) == b"\n" and len(blob) == int(size), "short Git object")
            blobs[oid] = blob
        return cls(name, commit, tree, entries, {p: blobs[oid] for p, (_, oid) in entries.items()})

    def text(self, path):
        return self.files.get(path, b"").decode("utf-8-sig", "replace")

    def records(self, path):
        return list(csv.DictReader(io.StringIO(self.text(path))))


def purl(kind, name, version):
    if kind not in {"npm", "nuget", "pypi"} or not version:
        return ""
    return f"pkg:{kind}/{quote(name, safe='/')}@{quote(version, safe='')}"


def sri(value):
    if not value:
        return ""
    for token in value.split():
        alg, _, part = token.partition("-")
        if alg in ("sha1", "sha256", "sha384", "sha512"):
            raw = base64.b64decode(part, validate=True)
            check(len(raw) == hashlib.new(alg).digest_size, "invalid SRI length")
            return alg + ":" + raw.hex()
    return ""


class Report:
    """Keep graph nodes occurrence-specific, including separate NuGet target contexts."""
    COLUMNS = {
        "licenses": "ref ecosystem name version context location relation flags license source integrity",
        "edges": "context parent child relation name requirement",
        "gaps": "code path item",
        "declarations": "file kind name value",
        "ledger-diff": "ecosystem finding context name version occurrence",
        "assets": "kind path sha256 bytes evidence status",
        "notices": "path sha256 fullstackhero mit_text",
        "legacy": "scope path evidence",
        "restores": "project status target_count normalized_sha256",
        "restore-inputs": "file git_sha256 status",
        "metadata": "name version declaration value nuspec_sha256 license_sha256 hash_comparison",
        "license-evidence": "package version kind path status sha256",
        "mobile-plugins": "file line package condition lock_version",
        "vendored": "file recorded_upstream_sha256 blob_sha256 status modification_marker",
        "files": "file mode oid sha256 bytes",
    }

    def __init__(self, tree):
        self.t = tree
        self.rows = {k: [] for k in self.COLUMNS}
        self.counts = Counter()
        self.components = {}
        self.depends = defaultdict(set)
        self.root = "repo-" + tree.commit
        self.sources = {}
        self.extra = {}
        self.checks = {}
        self.dependencies = set()

    def add(self, table_name, *fields):
        self.rows[table_name].append(fields)

    def gap(self, code, path, item=""):
        self.add("gaps", code, path, item)

    def legacy(self, scope, path, evidence):
        self.add("legacy", scope, path, evidence)

    def node(self, kind, name, version, context, loc, rel, flags="", lic="", source="", digest="",
             component_type="library"):
        values = tuple(map(cell, (kind, name, version, context, loc, rel, flags, lic, source, digest)))
        ref = "c-" + sha(encode(values))[:32]
        check(ref not in self.components, "duplicate component occurrence")
        self.add("licenses", ref, *values)
        comp = {"type": component_type, "name": name, "bom-ref": ref}
        if kind == "npm" and name.startswith("@") and "/" in name:
            comp["group"], comp["name"] = name.split("/", 1)
        if version:
            comp["version"] = version
        package_url = purl(kind, name, version)
        if package_url:
            comp["purl"] = package_url
        if lic:
            comp["licenses"] = [{"license": {"id" if lic in SIMPLE else "name": lic}}]
        if digest:
            alg, value = digest.split(":")
            check(alg in ("sha1", "sha256", "sha384", "sha512") and
                  len(value) == hashlib.new(alg).digest_size * 2 and re.fullmatch("[0-9a-f]+", value),
                  "invalid component hash")
            if kind != "nuget":
                comp["hashes"] = [{"alg": alg.upper().replace("SHA", "SHA-"), "content": value}]
        props = {"ecosystem": kind, "context": context, "occurrence": loc, "relationship": rel,
                 "flags": flags, "license-source": source}
        if kind == "nuget" and digest:
            # NuGet contentHash and the digest of a re-signed .nupkg may be different.
            props["nuget-content-hash"] = digest
        comp["properties"] = [{"name": "ghayl:" + k, "value": v} for k, v in props.items() if v]
        self.components[ref] = comp
        if kind in ("npm", "nuget", "pypi"):
            if LEGACY.search(name):
                self.legacy("dependency-" + rel, context, name)
            self.dependencies.add((kind, name.lower(), version))
        return ref

    def edge(self, context, parent, child, rel, name, requirement=""):
        self.add("edges", context, parent, child, rel, name, requirement)
        if child:
            self.depends[parent].add(child)

    def bom(self):
        top = {"type": "application", "bom-ref": self.root, "name": self.t.name, "version": self.t.commit,
               "properties": [{"name": "ghayl:git-tree", "value": self.t.tree},
                              {"name": "ghayl:scope", "value": "source and observed dependencies"}]}
        return {"bomFormat": "CycloneDX", "specVersion": "1.5", "version": 1,
                "metadata": {"component": top},
                "components": [self.components[k] for k in sorted(self.components)],
                "dependencies": [{"ref": k, "dependsOn": sorted(v)} for k, v in sorted(self.depends.items())],
                "compositions": [{"aggregate": "incomplete", "assemblies": [self.root]}]}

    def coverage(self):
        return {"files": len(self.t.files), "uniqueBlobs": len({oid for mode, oid in self.t.entries.values()}),
                "components": len(self.components), "packageIdentities": len(self.dependencies),
                "uniqueGraphEdges": sum(map(len, self.depends.values())),
                "tables": {k: len(v) for k, v in self.rows.items()}, "observations": dict(self.counts),
                "gaps": dict(Counter(x[0] for x in self.rows["gaps"])),
                "legacyMarkers": dict(Counter(x[0] for x in self.rows["legacy"])),
                "checks": self.checks}

    def content(self):
        result = dict(self.extra)
        for k, rows in self.rows.items():
            result[k + ".csv"] = table(self.COLUMNS[k].split(), rows)
        result["sbom.cdx.json"] = encode(self.bom())
        return result
