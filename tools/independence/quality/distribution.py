"""Offline checks of two local package payloads and supplemental local run metadata."""
from io import BytesIO
import re
from xml.etree import ElementTree
from zipfile import ZipFile

from evidence import check, digest, git_id, index, number, parse, relative


def inspect_template(archive, allowed, inventory, retained):
    paths = {p[8:] for p in archive.namelist() if p.startswith("content/")}
    check(len(set(allowed)) == len(allowed) and paths == set(allowed) and paths <= inventory.keys(),
          "template content differs from Git allowlist")
    identical, crlf, unexpected = 0, 0, []
    carried = []
    positives = {x["currentPath"]: x["oid"] for x in retained}
    for path in sorted(paths):
        raw = archive.read("content/" + path)
        exact = git_id(b"blob", raw)
        normalized = git_id(b"blob", raw.replace(b"\r\n", b"\n"))
        if inventory[path]["oid"] == exact:
            identical += 1
        elif inventory[path]["oid"] == normalized:
            crlf += 1
        else:
            unexpected.append(path)
        if positives.get(path) in (exact, normalized):
            carried.append(path)
    return {"contentFiles": len(paths), "exact": identical, "crlfOnly": crlf,
            "unexpected": unexpected, "inheritedInTemplate": carried}


def packages(reader, inventory, tree, retained):
    root = "packages/" + reader.subject + "/"
    manifest = reader.json(root + "manifest.json")
    check(manifest["subject"] == reader.subject and manifest["tree"] == tree, "wrong package subject")
    check(digest(reader.read(root + "build.log")) == manifest["logs"], "changed package build log")
    allowlist = reader.show(reader.subject, "templates/content-files.txt")
    check(git_id(b"blob", allowlist) == inventory["templates/content-files.txt"]["oid"], "wrong template list")
    allowed = allowlist.decode("utf-8-sig").splitlines()
    results = {}
    for name, item in index(manifest["packages"], "name").items():
        check(re.fullmatch(r"GhaylStack\.(?:CLI|NET\.StarterKit)\.[0-9][0-9a-zA-Z.-]*\.nupkg", name),
              "unrecognized package name")
        data = reader.read(root + name)
        check(len(data) == number(item["size"]) and digest(data) == item["sha256"], "wrong package bytes")
        with ZipFile(BytesIO(data)) as archive:
            names = [relative(x) for x in archive.namelist()]
            check(len({x.casefold() for x in names}) == len(names) and len(names) <= 50000 and
                  sum(f.file_size for f in archive.infolist()) <= 512 * 1024**2, "unexpected archive boundary")
            (spec,) = [x for x in names if x.endswith(".nuspec")]
            raw = archive.read(spec)
            check(b"<!DOCTYPE" not in raw.upper(), "invalid package metadata")
            metadata = ElementTree.fromstring(raw).find("{*}metadata")
            package = metadata.findtext("{*}id")
            version = metadata.findtext("{*}version")
            repo = metadata.find("{*}repository")
            check(package in ("GhaylStack.CLI", "GhaylStack.NET.StarterKit") and package not in results
                  and name == f"{package}.{version}.nupkg" and repo.get("commit") == reader.subject and
                  repo.get("url").lower().rstrip("/") == "https://github.com/ghaylstack/ghaylstack",
                  "unbound package metadata")
            results[package] = {"sha256": digest(data), "version": version, "entries": len(names),
                                "license": metadata.findtext("{*}license")}
            if package == "GhaylStack.NET.StarterKit":
                results[package].update(inspect_template(archive, allowed, inventory, retained))
    check(len(results) == 2 and len({v["version"] for v in results.values()}) == 1, "incoherent packages")
    return results


def local(reader, label):
    check(re.fullmatch(r"combined[0-9]+[a-z]?", label), "only combined public checks are eligible")
    root = "checks/" + label
    rows = {}
    for path in sorted(reader.path(root).glob("*.json")):
        check(re.fullmatch(r"[\w.-]+", path.stem), "wrong local check name")
        name = root + "/" + path.stem
        info = reader.json(name + ".json")
        check(info["commit"] == reader.subject and info["name"] == path.stem, "wrong local run subject")
        raw = reader.read(name + ".log")
        check(digest(raw) == info["logSHA256"], "wrong local log digest")
        row = {"exit": info["exit"], "timedOut": info["timed_out"], "logSha256": digest(raw)}
        if path.stem == "mobile-audit":
            report = parse(raw)
            check(report.get("auditReportVersion") == 2 and not report.get("error"), "invalid mobile audit")
            row["advisories"] = report["metadata"]["vulnerabilities"]
            check(number(row["advisories"]["total"]) == len(report["vulnerabilities"]), "audit count mismatch")
        if path.stem == "mobile-test":
            values = re.findall(r"(?m)^ℹ (tests|pass|fail|cancelled|skipped|todo) (\d+)\s*$",
                                raw.decode("utf-8-sig"))
            check(len(values) == len(dict(values)) == 6, "missing or duplicate mobile counters")
            counts = {k: int(v) for k, v in values}
            check(counts["tests"] > 0 and sum(counts.values()) == 2 * counts["tests"], "mobile total mismatch")
            row["counters"] = counts
        rows[path.stem] = row
    check(rows, "empty local run")
    return {"sourceLabel": label, "cleanCheckoutProven": False, "steps": rows}
