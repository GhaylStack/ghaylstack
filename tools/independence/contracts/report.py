"""Render the route and behavior matrix from a reviewed snapshot."""

import argparse
from collections import Counter, defaultdict
from pathlib import Path
import re

from matrix import read_capture


TENANT_CASES = {
    "Identity": "Account, role, group and session access must use the resolved tenant. Test self-service, anonymous token flows, impersonation limits and cross-tenant denial.",
    "Multitenancy": "Require authorized operators for tenant management. Reject inactive tenants and invalid overrides. Test expiry, grace, separate stores, theme and provisioning paths.",
    "Auditing": "Filter by tenant and permission, including correlation and security views. Preserve authorized operator investigations, actor IDs and record redaction.",
    "Files": "Validate tenant, owner, purpose, type and visibility during presign, finalize, download, move and restore. A file identifier alone grants no access.",
    "Webhooks": "Bind subscriptions, secrets and retries to the owning tenant. Retain destination validation, signature verification and delivery deduplication.",
    "Billing": "Exercise tenant balances, plans, invoices, wallet and operator scope, including unauthorized reads and duplicate charge prevention.",
    "Catalog": "Keep brand, category, product, stock and image associations within their owning tenant. Verify archive, restore, concurrency and duplicate keys.",
    "Tickets": "Retain department scope, SLA authorization, assignment, attachments, comments, history and trash boundaries.",
    "Notifications": "Address only the authenticated recipient and tenant. Do not leak unread counts, read receipts or event payloads to another account.",
    "Chat": "Enforce channel membership and tenant restrictions on messages, mentions, reactions, direct messages, files, presence and reconnect.",
    "Organizations": "Verify hierarchy visibility, multiple memberships, department boundaries, delegated rights and expiration.",
    "Workflows": "Reject actions outside the current step, assignment, active delegation or organization. Preserve state transitions and audit trails.",
    "Reporting": "Apply the same tenant and organizational restrictions to discovery, preview and export, including file and PDF streams.",
    "Platform": "Check authorized hub groups, one-time SSE handoff and health disclosure. Documentation paths have a dedicated authorization-result exception."
}


def route_key(verb, path):
    path = path.replace("{version:apiVersion}", "1").strip("/")
    return verb + " /" + re.sub(r"\{[^{}]*\}", "{}", path)


def cell(value):
    return str(value).replace("|", "\\|").replace("\n", " ")


def render(manifest, captured):
    src = captured["sources"]
    clients = captured["clients"]
    graph = captured["routes"]
    checks = captured["behavior"]
    by_module = defaultdict(list)
    client_refs = defaultdict(set)
    for route in graph["routes"]:
        by_module[route["owner"]].append(route)
    for call in clients["calls"]:
        if call["method"] == "dynamic" or call["path"] == "unresolved":
            continue
        client_refs[route_key(call["method"], call["path"])].add(call["app"])
    tests = src["potentialTestLinks"]
    failures = sum(not test["passed"] for test in checks)
    roles = Counter(row["role"] for row in graph["handlers"])
    anon = Counter(row["anonymousProbe"] for row in graph["routes"])
    permit = sum(bool(row["permissionSets"]) for row in graph["routes"])
    tests_by_project = Counter()
    for path, names in src["testDeclarations"].items():
        tests_by_project[path.split("/")[2]] += len(names)
    templates = src["template"]
    lines = [
        "# Functional contract matrix",
        "",
        f"Product revision `{manifest['commit']}`. This file captures one revision. Compare before and after with the same probe version. A metadata match alone cannot certify functional equivalence.",
        "",
        "## Scope and evidence",
        "",
        f"- The generated mediator and {len(graph['modules'])} application modules registered {sum(src['declarationCounts'].values())} module endpoints. "
        f"The platform mappings contributed {len(by_module['Platform'])} more, including SignalR transport routes and API documentation. "
        "The inline host mapping is counted separately.",
        f"- Permission metadata is present on {permit} endpoints. The authorization middleware ran without a caller for every mapped endpoint. "
        f"{anon['blocked-401']} returned 401 and {anon['continued']} reached the probe boundary. "
        "No endpoint handler ran. An SSE stream still needs a valid token. The documentation result handler can permit requests even when a fallback policy exists.",
        f"- Reflection found {roles['ICommandHandler']} command handlers, {roles['IQueryHandler']} query handlers, "
        f"{roles['IValidator']} validator contracts and {len(graph['contracts'])} exported non-abstract module contract types. "
        "The inventory records public property types, nullability, explicit JSON names and enum values. It does not reconstruct arbitrary serializer behavior.",
        f"- Independent behavior checks passed {len(checks) - failures} of {len(checks)}. "
        f"Source scanning found {sum(tests_by_project.values())} probable test declarations across {len(src['testProjects'])} projects. "
        "A theory can execute several cases. A declaration, path reference or permission guard does not establish that a test ran.",
        "- The isolated probe uses a transient key provider and no configured Redis. It never starts the API server, background workers, migrations or job scheduler. "
        "The authorization scope includes the production job adapter but cannot enqueue route-mapping jobs. No production state, credentials or network services are required by the probe.",
        "- Each module has a required tenant acceptance scenario below. Those scenarios still need data-backed integration results. "
        "Endpoint-local checks, organization scope and handler outcomes cannot be inferred from route metadata.",
        "",
        "## Replay",
        "",
        "Run from a trusted checkout containing the probe. Install the exact admin frontend dependencies first. Supply fresh output directories outside both trees. "
        "The candidate and baseline must each have a clean tracked product tree. Both builds target the API project and its dependencies. Full solution, Docker, browser, device, migration and template tests have separate evidence.",
        "",
        "```text",
        "npm ci --prefix clients/admin",
        "node tools/independence/contracts/client-tests.cjs clients/admin",
        "python -B tools/independence/contracts/matrix.py capture --subject <baseline> --admin-deps clients/admin --out <before>",
        "python -B tools/independence/contracts/matrix.py capture --subject <candidate> --admin-deps clients/admin --out <after>",
        "python -B tools/independence/contracts/matrix.py compare --before <before> --after <after> --expected-before <baseline-sha> --expected-after <candidate-sha> --report <delta.json>",
        "python -B tools/independence/contracts/report.py <after> <candidate-matrix.md>",
        "```",
        "",
        "Capture returns 1 for completed behavior checks with failures and 2 for incomplete evidence. Compare returns 1 for outstanding failures, missing checks or any exact contract change requiring review. "
        "Re-run capture against the candidate even when the baseline reports failures. The optional `--cache` path selects a local NuGet feed, without performing the separate online vulnerability audit. "
        "The diagnostic `--prebuilt` switch accepts previously built Release output. Its manifest is explicitly marked. "
        "Review `routes.json`, `clients.json`, `sources.json`, `behavior.json` and their hashes in `manifest.json`. Hashes detect local drift. Independent custody of baseline evidence remains necessary.",
        "",
        "## Independent executable checks",
        "",
        "| Check | Result | Observation |",
        "| --- | --- | --- |",
    ]
    for check in checks:
        lines.append(f"| `{check['id']}` | {'PASS' if check['passed'] else 'FAIL'} | {cell(check['failure'] or '')} |")
    lines.extend(["", "## Module registration and tenant acceptance", "",
                  "The API and migrator assembly lists match the discovered module set. The order comes from assembly metadata.",
                  "", "| Order | Owner | Endpoints | Required behavior |", "| ---: | --- | ---: | --- |"])
    order = [(module["order"], module["name"].removesuffix("Module")) for module in graph["modules"]] + [("–", "Platform")]
    for priority, owner in order:
        lines.append(f"| {priority} | {owner} | {len(by_module[owner])} | {TENANT_CASES.get(owner, 'Review required')} |")
    missing = [h for h in graph["handlers"] if not h["registered"]]
    lines.extend(["", "### Registration review", "",
                  f"The DI provider did not expose {len(missing)} discovered validator or handler contracts directly. "
                  "Nested validators can be consumed by their parent. Review standalone commands separately before treating an absent registration as intentional.", ""])
    for item in missing:
        lines.append(f"- `{item['consumer']}` for `{item['request']}`")
    lines.extend(["", "## API matrix", "",
                  "The route column expands the v1 URL segment while preserving route constraints. A dash in the method column denotes missing HTTP method metadata. "
                  "Policy records identify explicit authorization, fallback authorization, or an anonymous override. Permission names omit the common `Permissions.` prefix. Multiple permissions are conjunctive. "
                  "The response column lists declared status codes only. Client and integration references match normalized method/path patterns, with dynamic path segments collapsed. "
                  "Each T number counts possible source test files. A blank cell means no match by this limited scan.", ""])
    for route in src["hostRoutes"]:
        lines.append(f"- Host source only, `{route['method']} {route['path']}` with anonymous override `{route['allowAnonymous']}`. The probe did not launch this host.")
    for _, owner in order:
        lines.extend(["", f"### {owner}", "",
                      "| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |",
                      "| --- | --- | --- | --- | --- | --- |"])
        for item in by_module[owner]:
            methods = item["methods"] or ["–"]
            route = "/" + item["path"].lstrip("/").replace("{version:apiVersion}", "1")
            permissions = sorted({name.removeprefix("Permissions.") for group in item["permissionSets"] for name in group})
            rule = "anonymous" if item["allowAnonymous"] else item["authMode"]
            if permissions:
                rule += " · " + " + ".join(permissions)
            if item["limitPolicy"]:
                rule += " · limit " + item["limitPolicy"]
            if item["noRateLimit"]:
                rule += " · limiter off"
            codes = ", ".join(map(str, sorted({entry["statusCode"] for entry in item["responses"]})))
            for verb in methods:
                key = route_key(verb, route)
                refs = sorted(client_refs.get(key, ()))
                if tests.get(key):
                    refs.append("T" + str(len(tests[key])))
                lines.append(f"| `{verb} {cell(route)}` | {cell(item['name'] or '')} | {cell(rule)} | "
                             f"{item['anonymousProbe']} | {codes} | {', '.join(refs)} |")
    lines.extend(["", "## Web and mobile navigation", "",
                  f"TypeScript {clients['typescript']} parsed the router declarations and mobile section dictionary. "
                  "Index rows share their layout URL. A React route guard is a client-side control. The API must enforce all permissions independently.",
                  "", "| App | URL | Screen or redirect | Client route guard |", "| --- | --- | --- | --- |"])
    mobile_guards = {row["path"]: row.get("declaredPermission") for row in clients.get("screenSources", [])
                     if row["app"] == "mobile"}
    for screen in clients["screens"]:
        target = " → " + screen["redirect"] if screen.get("redirect") else ", ".join(screen["components"])
        guard = "ProtectedRoute" if screen.get("protectedRoute") else ""
        if screen["app"] == "mobile":
            guard = mobile_guards.get(screen["path"]) or ""
        if screen.get("guards"):
            guard += " · " + " / ".join(", ".join(group) for group in screen["guards"])
        index = " (index)" if screen.get("index") else ""
        lines.append(f"| {screen['app']} | `{screen['path']}`{index} | {cell(target)} | {cell(guard)} |")
    unknown = clients.get("unresolvedCalls", [c for c in clients["calls"]
                                              if c["path"] == "unresolved" or c["method"] == "dynamic"])
    unresolved = sum(item["path"] == "unresolved" for item in unknown)
    dynamic = sum(item["method"] == "dynamic" for item in unknown)
    mapped = sum(c["method"] != "dynamic" and c["path"] != "unresolved" for c in clients["calls"])
    excluded = len(clients.get("excludedCalls", []))
    delegated = clients.get("delegatedCalls")
    call_links = (f"The scan links {len(delegated)} one-hop imported calls to their transport helpers. "
                  "These caller links are separate from the direct reference count. " if delegated is not None else "")
    backend = {route_key(verb, row["path"]) for row in graph["routes"] for verb in row["methods"]}
    unmatched = set(client_refs) - backend
    matched = len(client_refs) - len(unmatched)
    lines.extend(["", "A navigation guard refers to menu visibility. It does not establish an API permission grant.",
                  "", f"The three clients contain {mapped} static method and path references. "
                  f"{matched} distinct normalized method and path pairs match a registered route. "
                  f"{len(unmatched)} pairs lack a route match. "
                  f"The scan kept {len(unknown)} uncertain calls separate, including {unresolved} unresolved paths "
                  f"and {dynamic} unknown HTTP verbs. These categories can overlap. "
                  f"The scan records {excluded} explicit exclusions for non-network operations. "
                  f"{call_links}"
                  "An unresolved transport wrapper and a statically identifiable caller may describe the same request. "
                  "References are candidates for review and do not prove that a screen makes a request. "
                  f"The scan indexes keys in {len(clients['catalogs'])} translation catalogs. It does not verify visual RTL, translation accuracy, notification delivery, storage permissions or accessibility.",
                  "", "Mobile permission references include " + ", ".join(f"`{p}`" for p in clients["mobilePermissions"]) + ".",
                  "", "## CLI and source template", "",
                  "Strict CLI option parsing is required. Execute each command's non-publishing checks separately. The update path must be isolated from the user's installed tools.",
                  "", "| Command | Arguments | Options |", "| --- | --- | --- |"])
    for name, settings in src["cli"].items():
        lines.append(f"| `g {name}` | {cell(', '.join(settings['arguments']))} | {cell(', '.join(settings['options']))} |")
    lines.extend(["", f"Template `{templates['identity']}` has aliases " + ", ".join(f"`{name}`" for name in templates["shortName"]) + ".",
                  "", "| Parameter | Type | Default |", "| --- | --- | --- |"])
    for name, spec in templates["parameters"].items():
        lines.append(f"| `{name}` | {spec['type']} | `{cell(spec['default'])}` |")
    lines.extend(["", "## Test inventory", "",
                  "These counts come from source declarations. Use framework test reports to determine executed cases, skips, failures and coverage.",
                  "", "| Project | Detected methods |", "| --- | ---: |"])
    for path in src["testProjects"]:
        name = Path(path).stem
        lines.append(f"| {name} | {tests_by_project[name]} |")
    lines.extend(["", f"The source inventory also lists {len(src['clientTestFiles'])} client test-related files and "
                  f"{len(src['migrationFiles'])} PostgreSQL migration source files excluding snapshots and designers. "
                  "No migration or rollback runs as part of this inventory.", ""])
    return "\n".join(lines)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("destination", type=Path)
    options = parser.parse_args()
    metadata, data = read_capture(options.directory)
    options.destination.parent.mkdir(parents=True, exist_ok=True)
    options.destination.write_text(render(metadata, data), encoding="utf-8", newline="\n")
