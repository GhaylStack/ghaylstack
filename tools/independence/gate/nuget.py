"""Validate the JSON output of dotnet package list against all solution projects."""
from pathlib import Path
import sys
from xml.etree import ElementTree
from evidence import Failed, label, passed, require, strict_json


def projects(path):
    source = ElementTree.parse(path)
    items = [entry.attrib["Path"].replace("\\","/") for entry in source.iter("Project")]
    require(items and len(set(items)) == len(items) and all(i.endswith(".csproj") for i in items),
            "unexpected solution format")
    return set(items)


def inspect(report, expected):
    require(set(report) == {"version","parameters","sources","projects"} and type(report["version"]) is int
            and report["version"] == 1 and report["parameters"].split() == ["--vulnerable","--include-transitive"]
            and report["sources"] == ["https://api.nuget.org/v3/index.json"], "incomplete NuGet audit")
    require(isinstance(report["projects"], list) and report["projects"], "no audited projects")
    observed = set()
    nonblocking = 0
    for project in report["projects"]:
        require(isinstance(project, dict) and set(project) <= {"path","frameworks"}, "unexpected project diagnostics")
        rel = project["path"].replace("\\","/").split("/src/", 1)[-1]
        if rel.startswith("src/"):
            rel = rel[4:]
        require(rel in expected and rel not in observed, "unknown or duplicate project")
        observed.add(rel)
        frameworks = project.get("frameworks", [])
        require(isinstance(frameworks, list), "invalid frameworks")
        for framework in frameworks:
            require(isinstance(framework, dict) and set(framework) <= {"framework","topLevelPackages","transitivePackages"}
                    and label(framework["framework"]), "framework scan")
            for group in ("topLevelPackages","transitivePackages"):
                packages = framework.get(group, [])
                require(isinstance(packages, list), "invalid package inventory")
                for pkg in packages:
                    require(label(pkg["id"]) and label(pkg["resolvedVersion"]) and isinstance(pkg["vulnerabilities"], list)
                            and pkg["vulnerabilities"], "no advisory details")
                    for item in pkg["vulnerabilities"]:
                        level = item["severity"].lower()
                        require(level in ("low","moderate","high","critical") and label(item["advisoryurl"]),
                                "invalid vulnerability")
                        passed(group != "topLevelPackages" and level not in ("high","critical"),
                               "blocking NuGet finding")
                        nonblocking += 1
    require(observed == expected, "missing solution projects")
    return nonblocking


if __name__ == "__main__":
    try:
        required = projects(Path("src/GhaylStack.slnx"))
        advisories = inspect(strict_json(Path(sys.argv[1]).read_bytes()), required)
        print(f"Audited {len(required)} projects. Remaining low or moderate transitive advisories: {advisories}")
    except Failed:
        sys.exit("A direct or high/critical transitive advisory requires remediation.")
    except Exception:
        sys.exit("The complete NuGet audit could not be verified.")
