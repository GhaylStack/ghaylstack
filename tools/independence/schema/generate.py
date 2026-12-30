"""Compile the pinned PostgreSQL declaration ledger into per-transition resources."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import re
import sys
from textwrap import indent

import ddl
from layouts import alternatives
import shape
import transfers

HOME = Path(__file__).resolve().parent
SOURCE = HOME / "contracts"
TARGET = HOME.parents[2] / "src" / "Host" / "GhaylStack.PostgresSchema"
DIGESTS = {
    "history": "564d2a28ccfef886be3c56647bedcbc6c214fa665202876ec215d742c975805a",
    "transitions": "4cebfb1810834f4d619d68d7d6ac208babd9a59cdf566cc20f42773bf6809648",
}


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def read_contract(name):
    raw = (SOURCE / f"postgres-{name}.json").read_bytes()
    require(hashlib.sha256(raw).hexdigest() == DIGESTS[name], "Declaration identity changed")
    return json.loads(raw)


def table_name(name):
    require(re.fullmatch(r"[a-z]+\.[A-Za-z][A-Za-z0-9]*", name), "Invalid managed table")
    return ".".join(f'"{part}"' for part in name.split("."))


def prevent_loss(relation, predicate="TRUE"):
    target = table_name(relation)
    return f"""DO $gs_fence$
BEGIN
    LOCK TABLE {target} IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM {target} WHERE {predicate}) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;"""


def preserve_messages():
    # After retirement there is no lossless way to assign messages in the
    # shared queues back to a module. An occupied system requires a restore.
    return """DO $gs_queues$
BEGIN
    IF pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NULL AND
       pg_catalog.to_regclass('"framework"."InboxMessages"') IS NULL AND
       NOT EXISTS (SELECT FROM public."__EFMigrationsHistory"
                   WHERE "MigrationId" IN ('20260807062955_EventingSchema',
                                            '20260807073222_OutboxClaimLease')) THEN
        RETURN;
    END IF;
    LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM pg_catalog.pg_class
               WHERE oid IN ('"framework"."OutboxMessages"'::pg_catalog.regclass,
                             '"framework"."InboxMessages"'::pg_catalog.regclass)
                 AND (relkind <> 'r' OR relrowsecurity OR relispartition OR relhasrules)) OR
       EXISTS (SELECT FROM "framework"."OutboxMessages") OR
       EXISTS (SELECT FROM "framework"."InboxMessages") THEN
        RAISE EXCEPTION 'Cannot reconstruct retired Identity queues. Restore the verified backup.';
    END IF;
END;
$gs_queues$;"""


def eventing_gate(owner):
    """Bind the first transfer to all Eventing facts, including index options."""
    require(len(owner["ids"]) == 2, "Review the Eventing owner")
    first, lease = owner["ids"]
    checks = [shape.render(owner, index) for index in range(3)]
    require(all("$gs_eventing$" not in text and "$gs_validate$" not in text for text in checks),
            "Invalid nested statement delimiter")
    return f"""DO $gs_eventing$
DECLARE
    created boolean;
    leased boolean;
BEGIN
    LOCK TABLE public."__EFMigrationsHistory" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    SELECT EXISTS (SELECT FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '{first}'),
           EXISTS (SELECT FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '{lease}')
    INTO created, leased;
    IF created THEN
        IF pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NULL OR
           pg_catalog.to_regclass('"framework"."InboxMessages"') IS NULL THEN
            RAISE EXCEPTION 'Identity retirement requires consistent local Eventing stores';
        END IF;
        LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages"
            IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    ELSIF leased THEN
        RAISE EXCEPTION 'Missing Eventing predecessor';
    END IF;
    IF leased THEN
        EXECUTE $gs_validate${checks[2]}$gs_validate$;
    ELSIF created THEN
        EXECUTE $gs_validate${checks[1]}$gs_validate$;
    ELSE
        EXECUTE $gs_validate${checks[0]}$gs_validate$;
    END IF;
END;
$gs_eventing$;"""


def future_ownership(owner, prefix):
    """A full upgrade must stop before a prior step can consume a legacy column."""
    tables = shape.state(owner, prefix)
    protect = {}
    for identifier in owner["ids"][prefix:]:
        for effect in owner["transitions"][identifier]["up"]:
            if effect["kind"] != "column" or effect["table"] not in tables:
                continue
            table = effect["table"]
            if (effect["name"] == "TenantId" and effect["before"] is None
                    and effect["after"].get("default") == ""):
                protect[table] = "TRUE"
            if (table == "chat.ChannelMembers" and effect["name"] == "IsMuted"
                    and effect["after"] is None and "IsMuted" in tables[table]["columns"]):
                protect.setdefault(table, '"IsMuted" IS DISTINCT FROM FALSE')
    if not protect:
        return None
    clauses = [f"EXISTS (SELECT FROM {table_name(table)} WHERE {predicate})"
               for table, predicate in sorted(protect.items())]
    condition = " OR\n       ".join(clauses)
    return f"""DO $gs_ownership$
BEGIN
    IF {condition} THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore';
    END IF;
END;
$gs_ownership$;"""


def empty_owner(owner):
    names = {table for prefix in range(len(owner["ids"]) + 1) for table in shape.state(owner, prefix)}
    checks = []
    for name in sorted(names):
        table = table_name(name)
        checks.append(f"""    IF pg_catalog.to_regclass('{table}') IS NOT NULL THEN
        LOCK TABLE {table} IN ACCESS EXCLUSIVE MODE NOWAIT;
        IF EXISTS (SELECT FROM {table}) THEN
            RAISE EXCEPTION 'Owner contains data. Restore the verified backup instead.';
        END IF;
    END IF;""")
    return "DO $gs_empty$\nBEGIN\n" + "\n".join(checks) + "\nEND;\n$gs_empty$;"


def forward_guard(owner, prefix):
    checks = [future_ownership(owner, prefix)]
    if "identity.RoleClaims" in shape.state(owner, prefix) and any(
            effect["kind"] == "data" and effect.get("table") == "identity.RoleClaims"
            for identifier in owner["ids"][prefix:]
            for effect in owner["transitions"][identifier]["up"]):
        checks.append(transfers.inspect_claims())
    return "\n".join(sql for sql in checks if sql)


def admission(owners):
    code = """// <auto-generated />
// Derived from the pending ownership and preference transitions.
#nullable enable
namespace GhaylStack.PostgresSchema;

internal static class PostgresAdmission
{
    internal static string? ForwardGuard(string owner, int prefix) => (owner, prefix) switch
    {
"""
    for name, owner in sorted(owners.items()):
        grouped = {}
        for prefix in range(len(owner["ids"])):
            sql = forward_guard(owner, prefix)
            if sql:
                grouped.setdefault(sql, []).append(str(prefix))
        for sql, values in grouped.items():
            code += f'        ("{name}", {" or ".join(values)}) => """\n'
            code += indent(sql, "            ") + '\n            """,\n'
    code += """        _ => null
    };

    internal static string RequireEmptyOwner(string owner) => owner switch
    {
"""
    for name, owner in sorted(owners.items()):
        code += f'        "{name}" => """\n'
        code += indent(empty_owner(owner), "            ") + '\n            """,\n'
    return code + """        _ => throw new System.InvalidOperationException("Unknown schema owner.")
    };
}
"""


def render_step(step, direction, eventing=None):
    require(direction in ("up", "down"), "Invalid direction")
    result = []
    protected = set()
    for effect in step[direction]:
        kind = effect["kind"]
        table = effect.get("table")
        name = effect.get("name")
        if kind == "data":
            if table == "framework.OutboxMessages":
                require(eventing is not None, "Missing Eventing evidence")
                result.append(eventing_gate(eventing))
            result.append(transfers.render(effect))
            continue
        if direction == "down":
            if (kind == "index" and table == "identity.RoleClaims"
                    and name == "IX_RoleClaims_RoleId_ClaimType_ClaimValue" and effect["after"] is None):
                # Removing the constraint cannot bring back consolidated IDs.
                result.append(prevent_loss(table))
            if kind == "table" and table == "identity.InboxMessages" and effect["before"] is None:
                result.append(preserve_messages())
            # A rollback of an occupied installation uses a restored backup.
            # Do not discard a column or a table just because the DDL is valid.
            if kind in ("table", "column") and effect["after"] is None and table not in protected:
                result.append(prevent_loss(table))
                protected.add(table)
        elif kind == "column":
            if table == "chat.ChannelMembers" and name == "IsMuted" and effect["after"] is None:
                result.append(prevent_loss(table, '"IsMuted" IS DISTINCT FROM FALSE'))
            if name == "TenantId" and effect["before"] is None and effect["after"].get("default") == "":
                # A default is not proof of tenant ownership.
                result.append(prevent_loss(table))
        result.append(ddl.render(effect))
        # A pre-2.0 reverse path gave the required Name column a default.
        # Both valid predecessors must converge on the same nullable declaration.
        if (direction == "up" and kind == "column" and table == "tenant.Tenants"
                and name == "Name" and effect["after"] == {"type": "text", "nullable": True}):
            result.append('ALTER TABLE "tenant"."Tenants" ALTER COLUMN "Name" DROP DEFAULT;')
    if not result:
        # The surrounding physical checks are mandatory even for model-only steps.
        result.append("""DO $gs_model$
BEGIN
    IF pg_catalog.pg_is_in_recovery() THEN
        RAISE EXCEPTION 'Model verification requires the writable primary';
    END IF;
END;
$gs_model$;""")
    sql = "\n\n".join(chunk.rstrip() for chunk in result) + "\n"
    require("$EF$" not in sql and "\x00" not in sql, "Unsafe embedded SQL")
    return sql


def registration(context, ids):
    model = context["context"]
    namespace = context["modelNamespace"]
    require(re.fullmatch(r"[A-Za-z]+DbContext", model), "Invalid context type")
    require(re.fullmatch(r"[A-Za-z0-9.]+", namespace), "Invalid model namespace")
    stem = model.removesuffix("DbContext")
    require(ids == sorted(set(ids)) and all(re.fullmatch(r"\d{14}_[A-Za-z0-9_ ]+", s) for s in ids),
            "Invalid migration identities")
    values = ",\n".join(f'        "{identifier}"' for identifier in ids)
    code = f"""// <auto-generated />
// Generated by the PostgreSQL declaration compiler.
using {namespace};
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GhaylStack.Migrations.PostgreSQL.Current.{stem};

partial class {model}ModelSnapshot
{{
    internal static void ConfigureCurrent(ModelBuilder model) =>
        new {model}ModelSnapshot().BuildModel(model);
}}

internal static class {stem}Sequence
{{
    internal static readonly string[] Ids =
    [
{values}
    ];
}}
"""
    for ordinal, identifier in enumerate(ids, 1):
        name = f"{stem}Transition{ordinal:02}"
        code += f"""
[DbContext(typeof({model}))]
[Migration("{identifier}")]
internal sealed class {name} : global::GhaylStack.PostgresSchema.PostgresTransition
{{
    public {name}() : base(nameof({model}), {ordinal}, {stem}Sequence.Ids)
    {{
    }}
"""
        if ordinal == len(ids):
            code += f"""
    protected override void BuildTargetModel(ModelBuilder modelBuilder) =>
        {model}ModelSnapshot.ConfigureCurrent(modelBuilder);
"""
        code += "}\n"
    return code


def compile_all():
    owners = read_contract("transitions")["owners"]
    contexts = read_contract("history")["history"]["contexts"]
    require(len(owners) == len(contexts) == 13, "Owner count changed")
    result = {}
    seen = set()
    for spec in contexts:
        name = spec["context"]
        owner = owners[name]
        ids = owner["ids"]
        require([x["id"] for x in spec["history"]] == ids and seen.isdisjoint(ids), "History disagreement")
        seen.update(ids)
        filename = f"Registration/{name}.g.cs"
        result[filename] = registration(spec, ids)
        variants = alternatives(owner)
        for prefix in range(len(ids) + 1):
            stem = f"Sql/{name}.{prefix:02}"
            result[stem + ".check.sql"] = (
                shape.render_variants(owner, prefix, variants[prefix]) if variants[prefix]
                else shape.render(owner, prefix)
            )
            if prefix:
                step = owner["transitions"][ids[prefix - 1]]
                for direction in ("up", "down"):
                    result[stem + "." + direction + ".sql"] = render_step(
                        step, direction, owners["EventingDbContext"])
    result["Registration/PostgresAdmission.g.cs"] = admission(owners)
    require(len(seen) == 59 and len(result) == 204, "Missing migration resources")
    return result


def replay(check):
    records = compile_all()
    observed = {path.relative_to(TARGET).as_posix()
                for src in ("Registration", "Sql") for path in (TARGET / src).rglob("*") if path.is_file()}
    require(not observed - records.keys(), "Unexpected resources require explicit review")
    changed = []
    for name, text in sorted(records.items()):
        path = TARGET / name
        require(path.resolve() == path and text.strip(), "Invalid resource")
        before = path.read_text(encoding="utf-8") if path.is_file() else None
        if text != before:
            changed.append(name)
            if not check:
                path.parent.mkdir(exist_ok=True)
                path.write_text(text, encoding="utf-8", newline="\n")
    if check and changed:
        print("Resources out of date", changed, file=sys.stderr)
        return 1
    print(f"{len(records)} resources reviewed, {len(changed)} changed.")
    return 0


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--check", action="store_true")
    raise SystemExit(replay(cli.parse_args().check))
