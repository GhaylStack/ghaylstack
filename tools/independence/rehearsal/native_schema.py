"""Read-only, catalog-only observations of the frozen disposable pg_restore copy."""

from pathlib import Path
import json
import re

from evidence import require

# Contract for the restored baseline. Never infer the required scope from the candidate.
PREFIX = {
    "Audit": 3, "Billing": 6, "Catalog": 10, "Chat": 7, "Eventing": 2, "Files": 3,
    "Identity": 11, "Notifications": 2, "Organizations": 1, "Tenant": 6, "Tickets": 4,
    "Webhook": 3, "Workflows": 1,
}
START = "    WITH managed AS ("
STOP = "    (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)"
# Return only aggregate counts and offsets in the *public contract*. Never select row data.
SUMMARY = """
, absent AS (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual),
extra AS (SELECT fact FROM actual EXCEPT ALL SELECT fact FROM expected)
SELECT pg_catalog.jsonb_build_array(
    (SELECT pg_catalog.count(*) FROM extra),
    COALESCE((SELECT pg_catalog.jsonb_agg(pg_catalog.encode(pg_catalog.sha256(pg_catalog.convert_to(fact::text, 'UTF8')), 'hex')) FROM absent), '[]'::jsonb),
    COALESCE((SELECT pg_catalog.jsonb_agg(pg_catalog.encode(pg_catalog.sha256(pg_catalog.convert_to(fact::text, 'UTF8')), 'hex')) FROM expected), '[]'::jsonb));
ROLLBACK;
"""


def contract_sql(text):
    require(text.count(START) == 1 and text.count(STOP) == 1 and
            text.index(START) < text.index(STOP), "Unexpected shape query structure")
    ctes = text[text.index(START):text.index(STOP)]
    require(ctes.count("$gs_expected$") == 2 and "actual(fact) AS (" in ctes,
            "Missing expected or actual catalog facts")
    # Reuse the exact reviewed projection, never submit a procedural or psql script.
    stripped = ctes.split("$gs_expected$")
    expected = json.loads(stripped[1])
    require(isinstance(expected, list) and expected and
            all(isinstance(row, list) and row and row[0] in {"e", "t", "c", "k", "i"} for row in expected),
            "Unexpected catalog fact")
    require(not re.search(r"[;\\]|--|/\*|\*/|\b(?:update|insert|delete|alter|copy|call|commit|execute|drop)\b",
                          stripped[0] + stripped[2], re.I) and "\n" not in stripped[1],
            "Expected one catalog projection")
    return ("BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;\n"
            "SET LOCAL statement_timeout = '15s';\nSET LOCAL lock_timeout = '3s';\n" +
            ctes + SUMMARY).encode()


def offsets(payload):
    result = json.loads(payload)
    require(isinstance(result, list) and len(result) == 3, "Unexpected comparison result")
    extra, absent, inventory = result
    require(type(extra) is int and 0 <= extra <= 100000 and isinstance(absent, list)
            and isinstance(inventory, list) and 0 < len(inventory) <= 10000
            and len(absent) <= len(inventory) and
            all(isinstance(item, str) and re.fullmatch("[0-9a-f]{64}", item)
                for item in absent + inventory) and all(item in inventory for item in absent),
            "Invalid catalog comparison")
    return extra, sorted(inventory.index(item) for item in absent)


def check_copy(server, candidate: Path):
    directory = candidate / "src/Host/GhaylStack.PostgresSchema/Sql"
    differences = 0
    for owner, prefix in PREFIX.items():
        file = directory / f"{owner}DbContext.{prefix:02d}.check.sql"
        require(file.is_file() and not file.is_symlink() and file.resolve().is_relative_to(candidate.resolve()),
                "Missing pinned inventory")
        extra, missing = offsets(server.sql(contract_sql(file.read_text(encoding="utf-8"))))
        if extra or missing:
            differences += 1
            print("Schema difference", owner, "extra", extra, "missing", len(missing),
                  "expected offsets", missing[:12], flush=True)
    require(not differences, "Restored physical schema is incompatible")
    print("Restored catalog inventories agree for 13 owners.", flush=True)
