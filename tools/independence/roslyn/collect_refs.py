"""Inventory compile-time references from a trusted, already restored .NET worktree.

No restore, evaluation of build targets, loading of assemblies, or access to external
repositories is performed here. The revision and finding scope are explicit inputs.
"""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys


def require(value, message):
    if not value:
        raise ValueError(message)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def unique_pairs(pairs):
    content = {}
    for key, value in pairs:
        require(key not in content, "Duplicate metadata key")
        content[key] = value
    return content


def metadata_doc(data):
    return json.loads(data, object_pairs_hook=unique_pairs)


def under(root, key):
    parts = key.replace("\\", "/").split("/")
    require(all(x and x.rstrip(" .") == x and ":" not in x and "\0" not in x for x in parts),
            "Invalid path component")
    item = root
    for part in parts:
        item = item / part
        require(not item.is_symlink() and not getattr(os.path, "isjunction", lambda _: False)(item),
                "Linked metadata path")
    require(item.resolve(strict=True).is_relative_to(root), "Reference outside the supplied root")
    return item


def read_catalog(repo, pin, packages, proxies=None):
    repo = repo.resolve(strict=True)
    packages = packages.resolve(strict=True)
    require(re.fullmatch("[a-f0-9]{40}", pin), "A full Git identifier is required")

    def git(*args):
        return subprocess.check_output(["git", "--no-replace-objects", "--no-lazy-fetch", "-C", repo, *args])

    require(git("rev-parse", "--verify", pin + "^{commit}").decode().strip() == pin, "Wrong revision")
    inputs = ("*.csproj", "*.props", "*.targets", "*packages.lock.json", "*nuget.config", "global.json")
    require(not git("diff", "--no-renames", "--name-only", pin, "--", *(":(icase)" + item for item in inputs)),
            "The restored project declarations differ from the pinned snapshot")

    projects, missing, assemblies = {}, [], {}
    for raw in git("ls-tree", "--full-tree", "-rz", "--name-only", pin).split(b"\0"):
        if not raw.lower().endswith(b".csproj"):
            continue
        name = raw.decode("utf-8")
        where = under(repo, name)
        asset = where.parent / "obj/project.assets.json"
        if not asset.exists():
            missing.append(name)
            continue
        require(under(where.parent, "obj/project.assets.json") == asset, "Unexpected asset location")
        document = metadata_doc(asset.read_bytes())
        settings = document["project"]["restore"]
        # Some Windows builds use an ephemeral drive alias for long repository paths.
        normalized = settings["projectPath"].replace("\\", "/")
        require(normalized.endswith("/" + name), "Asset belongs to a different project")
        frameworks = [k for k in document["targets"] if "/" not in k]
        require(len(frameworks) == 1 and re.fullmatch(r"net[0-9]+\.[0-9]+", frameworks[0]),
                "Provide a single supported target framework per project")
        references = []
        for library, entry in document["targets"][frameworks[0]].items():
            if entry["type"] != "package":
                continue
            metadata = document["libraries"][library]
            require(metadata["type"] == "package" and metadata.get("sha512"), "Incomplete package metadata")
            require(metadata["path"].casefold() == library.casefold(), "Package identity mismatch")
            for part in entry.get("compile", {}):
                if not part.lower().endswith(".dll"):
                    continue
                path = metadata["path"] + "/" + part
                if path not in assemblies:
                    file = under(packages, path)
                    require(file.is_file(), "Missing compile-time reference")
                    assemblies[path] = {"sha256": digest(file.read_bytes()), "package": library,
                                        "packageArchiveHash": metadata["sha512"]}
                require(assemblies[path]["package"] == library and
                        assemblies[path]["packageArchiveHash"] == metadata["sha512"],
                        "Conflicting package identity or archive fingerprint")
                references.append(path)
        globals_path = where.parent / "obj" / "Release" / frameworks[0] / (where.stem + ".GlobalUsings.g.cs")
        namespaces = []
        if globals_path.is_file():
            under(where.parent, globals_path.relative_to(where.parent).as_posix())
            for line in globals_path.read_text(encoding="utf-8-sig").splitlines():
                if not line.strip() or line.startswith("//"):
                    continue
                result = re.fullmatch(r"global using (?:global::)?([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*);", line)
                require(result, "Non-standard implicit import in " + name)
                namespaces.append(result.group(1))
        projects[name] = {"sourceSha256": digest(git("show", pin + ":" + name)),
                          "framework": frameworks[0], "references": sorted(set(references)),
                          "globalNamespaces": sorted(set(namespaces))}
    require(projects and assemblies, "No restored compile references")
    aliases = {} if proxies is None else metadata_doc(proxies.read_bytes())
    require(isinstance(aliases, dict) and all(isinstance(k, str) and k.endswith(".csproj")
            and k not in projects and v in projects for k, v in aliases.items()), "Invalid project proxy mapping")
    return {"revision": pin, "projects": projects, "missingProjects": missing, "assemblies": assemblies,
            "referenceProxies": aliases}


def main():
    if len(sys.argv) not in {5, 6}:
        raise SystemExit("Usage: collect_refs.py WORKTREE COMMIT NUGET_PACKAGES NEW_JSON [PROXIES_JSON]")
    result = read_catalog(Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3]),
                          Path(sys.argv[5]) if len(sys.argv) == 6 else None)
    with Path(sys.argv[4]).open("x", encoding="utf-8", newline="\n") as out:
        json.dump(result, out, sort_keys=True, indent=2, ensure_ascii=True)
        out.write("\n")
    print("Projects", len(result["projects"]), "missing", len(result["missingProjects"]),
          "compile-time references", len(result["assemblies"]))


if __name__ == "__main__":
    main()
