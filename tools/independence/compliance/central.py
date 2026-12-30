"""Resolve the repository's literal central NuGet version files using tracked XML only."""
import posixpath
import re

from model import safe_relative


def contract_default(path, root):
    if path != "tools/independence/contracts/Directory.Packages.props" or len(root) != 2:
        return False
    group = root[0]
    return (group.tag == "PropertyGroup" and not group.attrib and len(group) == 1
            and group[0].tag == "SubjectRoot" and not len(group[0])
            and group[0].attrib == {"Condition": "'$(SubjectRoot)' == ''"}
            and group[0].text == "$(MSBuildThisFileDirectory)../../..")


def import_target(path, root):
    # Only a single, unconditional forwarding import. Never merge or evaluate MSBuild.
    node = root[-1]
    if node.tag != "Import" or set(node.attrib) != {"Project"} or len(node) or (node.text or "").strip():
        return None
    value = node.get("Project")
    if value == "$(SubjectRoot)/src/Directory.Packages.props" and contract_default(path, root):
        return "src/Directory.Packages.props"
    value = value.replace("\\", "/")
    if len(root) != 1 or not re.fullmatch(r"(?:[a-zA-Z0-9_.-]+/)*Directory\.Packages\.props", value):
        return None
    target = posixpath.normpath(posixpath.join(posixpath.dirname(path), value))
    return target if safe_relative(target) else None


def literal_versions(root):
    versions = {}
    for group in root:
        if set(group.attrib) - {"Label"} or group.tag not in {"ItemGroup", "PropertyGroup"}:
            return None
        if group.tag == "PropertyGroup":
            if any(len(node) or node.attrib or "$" in (node.text or "") for node in group):
                return None
            continue
        for item in group:
            if item.tag != "PackageVersion" or set(item.attrib) - {"Include", "Version"}:
                return None
            if any(len(n) or n.attrib or n.tag not in {"Version", "IncludeAssets", "PrivateAssets"} for n in item):
                return None
            name = item.get("Include", "").lower()
            values = [v.text for v in item.findall("Version")]
            if "Version" in item.attrib:
                values.append(item.get("Version"))
            if name in versions or not re.fullmatch(r"[a-z0-9_.-]+", name) or len(values) != 1:
                return None
            if not re.fullmatch(r"[0-9]+(?:\.[0-9]+){0,3}(?:[-+][a-zA-Z0-9.+-]+)?", values[0] or ""):
                return None
            versions[name] = values[0]
    return versions or None


def central_versions(documents, path):
    """No central file is distinct from a present file whose contents cannot be verified."""
    if path is None:
        return {}
    seen = set()
    while path in documents and path not in seen:
        seen.add(path)
        root = documents[path]
        if root.tag != "Project" or root.attrib or (root.text or "").strip() or any(
                (child.tail or "").strip() for child in root):
            return None
        if root.find(".//Import") is None:
            return literal_versions(root)
        path = import_target(path, root)
    return None


def project_versions(report, project, documents, props, references):
    central = central_versions(documents, props)
    requests = {name: value or (central or {}).get(name.lower(), "") for name, value in references.items()}
    if props and (central is None or not all(requests.values())):
        report.gap("unverified-central-packages", project, props)
        central = None
    return requests, central
