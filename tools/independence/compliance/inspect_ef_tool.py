"""Bind a public dotnet-ef archive to its manifest without installing or loading the tool."""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[3]
MANIFEST = ".config/dotnet-tools.json"
TOOL = "dotnet-ef"
VERSION = "11.0.1"
PIN = "22de88a91374ea664482c11f5eaec7ad73fc91a61854bb198b6e3dd8debba920"
AUTHOR_CERT = "9A1B131BEE0605433056A4EA3815478A8E177961A968C6C0027C1093D1FEB630"
REPOSITORY_CERT = "1F4B311D9ACC115C8DC8018B5A49E00FCE6DA8E2855F9F014CA6F34570BC482D"
TOOL_DIRECTORY = "tools/net10.0/any/"
NAME = f"{TOOL}.{VERSION}.nupkg"
MAX_ARCHIVE = 25 * 1024 * 1024


def check(condition, message):
    if not condition:
        raise ValueError(message)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def unique(pairs):
    result = {}
    for key, value in pairs:
        check(key not in result, "Duplicate metadata key")
        result[key] = value
    return result


def read_json(raw):
    return json.loads(raw.decode("utf-8-sig"), object_pairs_hook=unique)


def validate_manifest(raw):
    data = read_json(raw)
    expected = {TOOL: {"version": VERSION, "commands": [TOOL], "rollForward": False}}
    check(isinstance(data, dict) and type(data.get("version")) is int and data["version"] == 1
          and data.get("isRoot") is True and data.get("tools") == expected
          and data["tools"][TOOL]["rollForward"] is False
          and set(data) == {"version", "isRoot", "tools"}, "Review the changed tool manifest")


def manifest_at(revision):
    check(re.fullmatch("[0-9a-f]{40}", revision), "Use a full Git revision")
    command = ["git", "--no-replace-objects", "--no-lazy-fetch", "-C", ROOT]
    pin = subprocess.check_output([*command, "rev-parse", "--verify", revision + "^{commit}"]).decode().strip()
    check(pin == revision, "Not a commit")
    raw = subprocess.check_output([*command, "show", revision + ":" + MANIFEST])
    validate_manifest(raw)
    return digest(raw)


def verify_bytes(raw):
    check(len(raw) <= MAX_ARCHIVE and digest(raw) == PIN, "Unexpected package bytes")
    env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_NOLOGO="1",
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1",
               DOTNET_GENERATE_ASPNET_CERTIFICATE="false")
    with tempfile.TemporaryDirectory(prefix="ghayl-package-") as folder:
        copy = Path(folder) / NAME
        copy.write_bytes(raw)
        result = subprocess.run(["dotnet", "nuget", "verify", copy, "--all", "--verbosity", "normal",
                                 "--certificate-fingerprint", AUTHOR_CERT], cwd=ROOT, env=env,
                                timeout=180, capture_output=True, check=False)
        check(digest(copy.read_bytes()) == PIN, "Package changed during verification")
    log = (result.stdout + result.stderr).decode("utf-8", "replace")
    return parse_verification(log, result.returncode)


def parse_verification(log, status):
    check(status == 0 and not re.search(r"\bNU\d{4}\b|\b(warning|error)\b", log, re.I),
          "SDK package verification failed or issued a diagnostic")
    sections = re.split(r"(?m)^Signature type: ", log)
    check(len(sections) == 3, "Expected an author and a repository signature")
    for section, category, expected in ((sections[1], "Author", AUTHOR_CERT),
                                        (sections[2], "Repository", REPOSITORY_CERT)):
        match = re.search(r"(?m)^\s*SHA256 hash:\s*([A-F0-9]{64})\s*$", section)
        check(section.partition("\n")[0].strip() == category and match and match[1] == expected,
              "Required signature or certificate is missing")
    return {"method": "dotnet nuget verify --all with author certificate constraint",
            "authorCertificateSha256": AUTHOR_CERT.lower(),
            "repositoryCertificateSha256": REPOSITORY_CERT.lower()}


def inspect(raw):
    check(digest(raw) == PIN, "Metadata requires the reviewed archive")
    with zipfile.ZipFile(io.BytesIO(raw)) as package:
        files = package.namelist()
        check(len(set(f.casefold() for f in files)) == len(files), "Ambiguous paths")
        check(sum(f.file_size for f in package.infolist()) <= 5 * MAX_ARCHIVE, "Review archive size")
        check(package.testzip() is None and ".signature.p7s" in files, "Missing or corrupt package data")
        entries = {path: digest(package.read(path)) for path in sorted(files)}

        def xml(path):
            content = package.read(path)
            check(b"<!DOCTYPE" not in content.upper(), "Document types are unsupported")
            return ET.fromstring(content)

        spec = xml(TOOL + ".nuspec").find("{*}metadata")
        check(spec is not None and spec.findtext("{*}id") == TOOL
              and spec.findtext("{*}version") == VERSION, "Wrong metadata identity")
        check([n.get("name") for n in spec.findall("{*}packageTypes/{*}packageType")] == ["DotnetTool"],
              "Unexpected package type")
        license_element = spec.find("{*}license")
        check(license_element is not None and license_element.get("type") == "expression"
              and license_element.text == "MIT", "Review license declaration")
        repo = spec.find("{*}repository")
        check(repo is not None and repo.get("url") == "https://github.com/dotnet/dotnet"
              and re.fullmatch(r"[a-f0-9]{40}", repo.get("commit", "")), "Review repository declaration")
        check(not spec.findall(".//{*}dependency"), "New declared package dependencies")
        commands = xml(TOOL_DIRECTORY + "DotnetToolSettings.xml").findall(".//{*}Command")
        check([item.attrib for item in commands] == [
            {"Name": TOOL, "Runner": "dotnet", "EntryPoint": TOOL + ".dll"}], "Unexpected tool entry point")
        descriptors = [name for name in files if name.endswith(".deps.json")]
        check(descriptors == [TOOL_DIRECTORY + TOOL + ".deps.json"], "Unexpected dependency descriptors")
        deps = read_json(package.read(descriptors[0]))
        key = TOOL + "/" + VERSION
        tfm = deps["runtimeTarget"]["name"]
        check(set(deps["libraries"]) == {key} and deps["libraries"][key]["type"] == "project"
              and set(deps["targets"]) == {tfm} and set(deps["targets"][tfm]) == {key}
              and deps["targets"][tfm][key] == {"runtime": {TOOL + ".dll": {}}}, "Unexpected dependency graph")
        runtimes = {}
        for path in sorted(files):
            if path.endswith(".runtimeconfig.json"):
                options = read_json(package.read(path))["runtimeOptions"]
                runtimes[path] = {k: options[k] for k in ("tfm", "rollForward", "framework")}
        return {"fileSha256": entries, "licenseExpression": license_element.text,
                "requiresLicenseAcceptance": spec.findtext("{*}requireLicenseAcceptance") == "true",
                "declaredRepository": repo.attrib, "entryPoint": TOOL_DIRECTORY + TOOL + ".dll",
                "nuspecPackageDependencies": [], "descriptorLibraries": sorted(deps["libraries"]),
                "runtimeRequirements": runtimes,
                "binaries": [p for p in entries if p.endswith((".dll", ".exe"))]}


def evaluate(package, revision):
    manifest = manifest_at(revision)
    check(not package.is_symlink() and package.is_file() and package.stat().st_size <= MAX_ARCHIVE,
          "Supply a regular local archive")
    raw = package.read_bytes()
    signatures = verify_bytes(raw)
    return {"schema": 1, "revision": revision, "manifest": MANIFEST, "manifestSha256": manifest,
            "package": NAME, "archiveSha256": PIN, "signatures": signatures, **inspect(raw),
            "limitations": [
                "Metadata and signature verification only. No tool installation or execution.",
                "The command descriptor does not establish dependencies of bundled helpers or runtime loading.",
                "Source reproduction, release inclusion, attribution sufficiency and legal acceptance remain open."]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--commit", required=True)
    args = parser.parse_args()
    try:
        result = evaluate(args.archive, args.commit)
    except (OSError, ValueError, KeyError, subprocess.SubprocessError, zipfile.BadZipFile, ET.ParseError) as error:
        print(f"Tool audit incomplete ({type(error).__name__}).", file=sys.stderr)
        return 2
    print(json.dumps(result, sort_keys=True, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
