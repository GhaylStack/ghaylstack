"""Frozen synthetic webhook rotation in the isolated three-tenant CI database."""

import base64
from contextlib import contextmanager
import json
import os
from pathlib import Path
import re
import secrets
import tempfile

from evidence import compare, external_counts, require

DB = "gs_snapshot_rehearsal"
KIT = "3c09a8d587ceccd95806b8be06d7d073f1d42c05"
TABLE = "webhooks.Subscriptions"
INVENTORY = {"acme": 1, "globex": 1, "root": 1}
ROLE = "snapshot_operator"
SQL = b"""
    SELECT json_build_array("TenantId",
        encode(sha256(convert_to((to_jsonb(s) - 'ProtectedSecret')::text, 'UTF8')), 'hex'),
        encode(sha256(convert_to("ProtectedSecret", 'UTF8')), 'hex'))
    FROM ONLY webhooks."Subscriptions" s
    WHERE "ProtectedSecret" IS NOT NULL AND "ProtectedSecret" <> ''
        AND "EventsCsv" = 'Rehearsal' AND NOT "IsActive";
"""


def bindings(cluster):
    rows = {}
    for line in cluster.sql(SQL).splitlines():
        tenant, fixed, protected = json.loads(line)
        require(tenant in INVENTORY and tenant not in rows and
                all(isinstance(x, str) and re.fullmatch("[a-f0-9]{64}", x) for x in (fixed, protected)),
                "Invalid or duplicate synthetic subscription")
        rows[tenant] = (fixed, protected)
    require(rows.keys() == INVENTORY.keys(), "Incomplete subscription inventory")
    return rows


def rotation_only(before, after, old_rows, new_rows):
    # Whole-row fingerprints still have to agree on every other table. On this one
    # table require exactly three rows, each bound to the same tenant, ID and every
    # non-secret field. Both builds also authenticate the per-actor challenge in Probe.
    require(before["counts"] == after["counts"] and before["tables"][TABLE][0] == len(INVENTORY)
            and after["tables"][TABLE][0] == len(INVENTORY), "Unexpected subscription count")
    require(old_rows.keys() == new_rows.keys() == INVENTORY.keys(), "Unexpected subscription scope")
    for name in INVENTORY:
        require(old_rows[name][0] == new_rows[name][0] and old_rows[name][1] != new_rows[name][1],
                "Secret failed to rotate or other fields changed")
    require(before["tables"][TABLE] != after["tables"][TABLE], "Expected the ciphertext to change")
    normalized = {**after, "tables": {**after["tables"], TABLE: before["tables"][TABLE]}}
    compare(before, normalized)


@contextmanager
def ring(operator, sidecar):
    # Only the ephemeral operator process sees this directory. The Docker mount is read-only,
    # with the non-root host runner uid. No ring content goes in build output or workflow logs.
    external_counts(sidecar)
    entries = json.loads(sidecar)["Ring"]
    require(0 < len(entries) <= 32, "Unexpected synthetic ring size")
    with tempfile.TemporaryDirectory(dir=operator, prefix="witness-") as directory:
        folder = Path(directory)
        for number, entry in enumerate(entries):
            raw = base64.b64decode(entry, validate=True)
            require(0 < len(raw) <= 65536, "Unexpected key size")
            item = folder / f"entry-{number}.xml"
            with item.open("xb") as stream:
                stream.write(raw)
            item.chmod(0o400)
        yield "/app/" + folder.name


def transfer(cluster, operator, sidecar, reverse=False):
    require(os.getuid() > 0 and os.getgid() > 0, "Non-root disposable runner required")
    cluster.check_catalog()
    password = secrets.token_hex(32)
    # The username and ACLs are fixed. Only locally generated hex reaches the SQL input.
    # Rehearsal drops the entire disposable cluster on failure.
    cluster.sql(b"""
        CREATE ROLE snapshot_operator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
            NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD '""" + password.encode("ascii") + b"""';
        GRANT USAGE ON SCHEMA webhooks TO snapshot_operator;
        GRANT SELECT, UPDATE ON webhooks."Subscriptions" TO snapshot_operator;
    """)
    try:
        with ring(operator, sidecar) as folder:
            def perform(command, already, field, count):
                request = {"Database": DB, "Role": ROLE, "Port": 5432, "KeyRing": folder,
                           "Tenants": INVENTORY,
                           "Confirmation": f"isolated-nonproduction/{command}/{DB}/{ROLE}"}
                response = cluster.invoke(
                    operator, ["GhaylStack.WebhookUpgrade.dll", command],
                    {"GS_WEBHOOK_SNAPSHOT_PASSWORD": password}, "Webhook operator " + command,
                    json.dumps(request).encode(), operator=True)
                expected = f"{command} complete rows=3 empty=0 already={already} {field}={count}"
                require(response.strip() == expected.encode(), "Unexpected webhook rotation evidence")
                print("Webhook operator", expected, flush=True)

            plan, apply, verify = (("plan-rollback", "rollback", "verify-rollback")
                                   if reverse else ("plan", "apply", "verify"))
            initial = bindings(cluster)
            perform(plan, 0, "pending", 3)
            require(initial == bindings(cluster), "Planning wrote subscription data")
            perform(apply, 0, "changed", 3)
            rotated = bindings(cluster)
            perform(verify, 3, "pending", 0)
            perform(apply, 3, "changed", 0)
            require(rotated == bindings(cluster), "Repeated rotation was not idempotent")
            return initial, rotated
    finally:
        cluster.sql(b"""
            REVOKE SELECT, UPDATE ON webhooks."Subscriptions" FROM snapshot_operator;
            REVOKE USAGE ON SCHEMA webhooks FROM snapshot_operator;
            DROP ROLE snapshot_operator;
        """)
