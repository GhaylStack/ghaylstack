"""Conservative source inventory. A possible test link is never counted as a test result."""

import json
import os
import re
import subprocess
from collections import Counter, defaultdict
from pathlib import Path


def git(root, *arguments):
    return subprocess.check_output(["git", *arguments], cwd=root, encoding="utf-8").strip()


def read(root: Path, file: str):
    location = root / file
    # Git can check out deep paths on Windows even when the Python process
    # has not opted into Win32 long paths. Preserve checkout identity.
    if os.name == "nt" and location.is_absolute() and not str(location).startswith("\\\\"):
        location = Path("\\\\?\\" + str(location))
    return location.read_text(encoding="utf-8-sig")


def test_references(root, paths):
    # This produces navigational hints only, not coverage. Keep only HTTP verb
    # and route shapes, never test data, arbitrary constants or query strings.
    names = dict(re.findall(
        r'const\s+string\s+(\w+BasePath)\s*=\s*"(/api/v[0-9]+[^"]*)"',
        read(root, "src/Tests/Integration.Tests/Infrastructure/TestConstants.cs"),
    ))
    hit = re.compile(
        r'(?:\.(Get|Post|Patch|Put|Delete)(?:AsJson|FromJson)?Async(?:<[^;()]+?>)?\('
        r'|HttpMethod\.(Get|Post|Patch|Put|Delete),)\s*'
        r'(?:\$?"([^"\n]+)"|TestConstants\.(\w+BasePath))'
    )
    mapping = defaultdict(set)
    cases = {}
    for file in paths:
        if not file.startswith("src/Tests/") or not file.endswith(".cs"):
            continue
        content = read(root, file)
        declarations = re.findall(
            r'\[(?:\w+\.)?(?:Fact|Theory)(?:Attribute)?(?:\([^\]]*\))?\]'
            r'(?:\s*\[[^\]]+\])*\s*public\s+(?:static\s+)?(?:async\s+)?'
            r'(?:void|Task|ValueTask)\s+(\w+)\s*\(', content
        )
        if not declarations:
            continue
        cases[file] = sorted(declarations)
        if "/Integration." not in file:
            continue
        roots = dict(re.findall(r'const\s+string\s+(\w+)\s*=\s*"(/api/v[0-9]+[^"]*)"', content))
        for first, second, literal, constant in hit.findall(content):
            value = literal or names.get(constant, "")
            value = re.sub(r"\{TestConstants\.(\w+BasePath)\}", lambda m: names.get(m[1], ""), value)
            value = re.sub(r"\{(\w+)\}", lambda m: roots.get(m[1], "{}"), value)
            value = re.sub(r"\{[^{}]+\}", "{}", value.partition("?")[0])
            if value.startswith(("/api/", "/health/")):
                mapping[(first or second).upper() + " " + value.rstrip("/")].add(file)
    return cases, {key: sorted(files) for key, files in sorted(mapping.items())}


def capture(root: Path):
    tracked = git(root, "ls-files", "-z", "--", "src", "clients", ".template.config", "templates").split("\0")
    api = read(root, "src/Host/GhaylStack.Api/Program.cs")
    migrator = read(root, "src/Host/GhaylStack.DbMigrator/Program.cs")
    tests, links = test_references(root, tracked)

    def registration(source):
        module_list = re.search(r'\bmoduleAssemblies\s*=\s*(?:new\s+Assembly\[\]\s*)?[{\[](.+?)[}\]];', source, re.S)
        if not module_list or not re.search(r'\.AddModules\(\s*moduleAssemblies\s*\)', source):
            raise ValueError("Review host assembly discovery before comparing the snapshot")
        return sorted(re.findall(r'typeof\((?:[\w.]+\.)?(\w+Module)\)\.Assembly', module_list[1]))

    def direct_routes(source):
        # The only host-owned inline route at the pinned baseline is a simple GET.
        # Stop on a new expression or verb instead of claiming it was exercised.
        declarations = re.findall(r'\bapp\.Map([A-Z]\w*)\s*\(', source)
        observed = [
            {"method": verb.upper(), "path": path, "allowAnonymous": ".AllowAnonymous()" in chain}
            for verb, path, chain in re.findall(
                r'\bapp\.Map(Get|Post|Delete|Put|Patch)\(\s*"([^"]*)"\s*,(.*?);',
                source, re.S
            )
        ]
        if len(observed) != len(declarations):
            raise ValueError("Review non-literal or non-standard host mappings")
        return observed

    cli = read(root, "src/Tools/CLI/Program.cs")
    commands = {}
    for command, name in re.findall(r'\.AddCommand<(\w+)>\(\s*"([\w-]+)"\s*\)', cli):
        settings = read(root, f"src/Tools/CLI/Commands/{command}.cs")
        commands[name] = {
            "arguments": re.findall(r'\[CommandArgument\(\d+,\s*"([^"]+)"\)\]', settings),
            "options": dict(re.findall(r'\[CommandOption\("([^"]+)"\)\](?:\s*\[DefaultValue\((true|false)\)\])?', settings)),
        }
    definition = json.loads(read(root, ".template.config/template.json"))
    template = {
        "identity": definition["identity"],
        "shortName": definition["shortName"],
        "parameters": {name: {"type": spec.get("datatype"), "default": spec.get("defaultValue")}
                       for name, spec in definition["symbols"].items() if spec["type"] == "parameter"},
    }
    module_counts = Counter()
    for file in tracked:
        if file.startswith("src/Modules/") and file.endswith(".cs"):
            module_counts[file.split("/")[2]] += len(re.findall(
                r'\.Map(?:Get|Post|Delete|Put|Patch|Methods|Head|Options)\s*\(',
                re.sub(r'(?m)^\s*//.*$', "", read(root, file))))
    return {
        "apiModules": registration(api),
        "migratorModules": registration(migrator),
        "hostRoutes": direct_routes(api),
        "declarationCounts": dict(sorted(module_counts.items())),
        "cli": commands,
        "strictParsing": ".UseStrictParsing()" in cli,
        "template": template,
        "testDeclarations": tests,
        "potentialTestLinks": links,
        "testProjects": [path for path in tracked if path.startswith("src/Tests/") and path.endswith(".csproj")],
        "clientTestFiles": [file for file in tracked if file.startswith("clients/") and
                            (file.endswith((".spec.ts", ".test.ts", ".test.mjs")) or "/tests/" in file)],
        "migrationFiles": [file for file in tracked if file.startswith("src/Host/GhaylStack.Migrations.")
                           and file.endswith(".cs") and not file.endswith(("Snapshot.cs", ".Designer.cs"))],
    }
