"""A fixed three-database rehearsal inside run.py's private, temporary network.

There are no URL, database, credential, file or backup inputs. New tenant owner
credentials live only for the duration of the experiment and the in-memory copies.
No cluster, archive, row, SQL error or connection string is printed or uploaded.
"""
from dataclasses import dataclass
import json
from pathlib import Path
import re
import secrets

from evidence import canonical, digest, require
from rotation import DB

OWNERS = ("acme", "globex")
TARGETS = ("root", *OWNERS)
SNAPSHOT = Path(__file__).with_name("snapshot.sql")
HISTORY = "src/Host/GhaylStack.Migrations.PostgreSQL"


def database(tenant):
    require(tenant in TARGETS and DB == "gs_snapshot_rehearsal", "Unexpected fixture name")
    return DB if tenant == "root" else "gs_dedicated_" + tenant


def principal(tenant):
    require(tenant in OWNERS, "Expected a dedicated fixture")
    return "gs_owner_" + tenant


def password_for(keys, tenant):
    require(tenant in OWNERS and set(keys) == set(OWNERS) and
            all(type(value) is str and re.fullmatch("[0-9a-f]{48}", value) for value in keys.values()) and
            len(set(keys.values())) == len(OWNERS), "Invalid ephemeral fixture credentials")
    return keys[tenant]


def target(keys, tenant):
    return (f"Host=127.0.0.1;Port=5432;Database={database(tenant)};Username={principal(tenant)};"
            f"Password={password_for(keys, tenant)};Pooling=false")


def command(server, tenant, sql):
    return server.pg("psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=sqlstate",
                     "-U", "postgres", "-d", database(tenant), stdin=sql)


def bootstrap(server, keys):
    # Only an otherwise empty disposable database is eligible for this experiment.
    require(server.sql(b"SELECT to_regclass('tenant.\"Tenants\"') IS NULL;").strip() == b"t",
            "Found a tenant catalog before establishing the fixture")
    for tenant in OWNERS:
        role = principal(tenant)
        name = database(tenant)
        key = password_for(keys, tenant)
        server.sql(f"""
            CREATE ROLE {role} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD '{key}';
            CREATE DATABASE {name} OWNER {role};
        """.encode())
    for name in map(database, TARGETS):
        server.sql(f"REVOKE CONNECT ON DATABASE {name} FROM PUBLIC;".encode())
    assert_access(server)


def assert_access(server):
    for tenant in OWNERS:
        role = principal(tenant)
        for other in TARGETS:
            result = server.sql(f"""
                SELECT has_database_privilege('{role}', '{database(other)}', 'CONNECT');
            """.encode())
            require(result.strip() == (b"t" if tenant == other else b"f"),
                    "Unexpected cross-database access")


def initialize_tenants(server, keys):
    for tenant in OWNERS:
        address = target(keys, tenant)
        server.sql(f"""
            INSERT INTO tenant."Tenants"
                ("Id", "Identifier", "Name", "ConnectionString", "AdminEmail", "IsActive", "ValidUpto")
            VALUES ('{tenant}', '{tenant}', '{tenant}', '{address}', 'admin@{tenant}.invalid',
                    true, CURRENT_TIMESTAMP + INTERVAL '30 days');
        """.encode())
    assert_routes(server, keys)


def assert_routes(server, keys):
    # Never follow a restored connection value unless the entire routing set
    # equals our independently constructed loopback-only fixture.
    rows = server.sql(b"""
        SELECT json_build_array("Id", "Identifier", "ConnectionString")
        FROM tenant."Tenants" ORDER BY "Id" COLLATE "C";
    """)
    observed = [json.loads(line) for line in rows.splitlines()]
    expected = [[name, name, target(keys, name)] for name in OWNERS] + [["root", "root", ""]]
    require(observed == expected, "Unexpected restored destination")
    assert_access(server)


def required_history(baseline, complete):
    excluded = set()
    for owner in ("Billing", "MultiTenancy"):
        paths = list((baseline / HISTORY / owner).glob("*.Designer.cs"))
        require(len(paths) == 6, "Platform migration roster changed")
        excluded.update(p.name.removesuffix(".Designer.cs") for p in paths)
    require(len(complete) == len(set(complete)) == 59 and len(excluded) == 12
            and excluded.issubset(complete), "Incomplete migration ownership")
    return {"root": sorted(complete), **{tenant: sorted(set(complete) - excluded) for tenant in OWNERS}}


def observe(server, name, expected):
    result = command(server, name, SNAPSHOT.read_bytes())
    rows = [json.loads(line) for line in result.splitlines()]
    group = lambda kind: [entry[1:] for entry in rows if entry[0] == kind]
    require(all(row[0] in {"engine", "migration", "violation", "ddl", "table", "sequence"} for row in rows),
            "Unexpected catalog result")
    engine = group("engine")
    require(len(engine) == 1 and engine[0][:3] == ["180007", "i", "en-US-u-ka-shifted"]
            and engine[0][3] and engine[0][4:] == ["UTF8"], "Database locale or version mismatch")
    require(sorted(group("violation")) == [["invalid indexes", 0], ["tenant role mismatch", 0],
                                          ["unvalidated constraints", 0]], "Invalid dedicated relationship")
    require(sorted(group("migration")) == [[value] for value in expected], "Wrong history owner")
    require({"column", "constraint", "index", "extension"} <= {item[0] for item in group("ddl")},
            "Missing schema evidence")
    tables = {}
    for table, count, hashes in group("table"):
        require(table not in tables and count == len(hashes) and
                all(re.fullmatch("[0-9a-f]{64}", h) for h in hashes), "Invalid table observation")
        tables[table] = [count, digest(canonical(sorted(hashes)))]
    require(len(tables) == (59 if name == "root" else 46) and
            all(tables.get(key, [0])[0] > 0 for key in ("identity.Users", "identity.Roles", "identity.UserRoles",
                                                       "identity.RoleClaims", "audit.AuditRecords")),
            "Incomplete identity fixture")
    if name != "root":
        require(not any(t.startswith(("billing.", "tenant.")) for t in tables), "Platform data on tenant target")
    for relation in ("identity.Users", "identity.Roles", "identity.RoleClaims", "audit.AuditRecords"):
        schema, table = relation.split(".")
        check = f"""SELECT count(*) FROM {schema}."{table}" WHERE "TenantId" IS DISTINCT FROM '{name}';"""
        require(command(server, name, check.encode()).strip() == b"0", "Foreign tenant data detected")
    rest = sorted((r for r in rows if r[0] != "table"), key=canonical)
    return {"rows": sum(x[0] for x in tables.values()), "tables": len(tables),
            "history": len(expected), "digest": digest(canonical([rest, tables]))}


def snapshot(server, keys, history):
    assert_routes(server, keys)
    return [observe(server, name, history[name]) for name in TARGETS]


@dataclass(frozen=True, repr=False)
class Copy:
    name: str
    payload: bytes
    checksum: str


def integrity(bundle):
    require(type(bundle) is tuple and tuple(item.name for item in bundle) == TARGETS,
            "Incomplete recovery set")
    for item in bundle:
        require(item.payload.startswith(b"PGDMP") and len(item.payload) > 1000 and
                digest(item.payload) == item.checksum, "Invalid archive")
    require(len({item.checksum for item in bundle}) == len(TARGETS), "Duplicate recovery member")


def backup(server):
    entries = []
    for name in TARGETS:
        data = server.pg("pg_dump", "-U", "postgres", "--format=custom", "--dbname", database(name))
        entries.append(Copy(name, data, digest(data)))
    result = tuple(entries)
    integrity(result)
    return result


def restore(server, bundle, keys):
    integrity(bundle)
    bootstrap(server, keys)
    for name in TARGETS:
        rows = command(server, name, b"""
            SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE c.relkind IN ('r','p','S') AND n.nspname !~ '^(pg_|information_schema$)';
        """)
        require(rows.strip() == b"0", "Refuse nonempty destination")
    for item in bundle:
        server.pg("pg_restore", "-U", "postgres", "--single-transaction", "--exit-on-error",
                  "--dbname", database(item.name), stdin=item.payload)
    assert_routes(server, keys)


def exercise(stack, old, new, baseline, complete):
    keys = {tenant: secrets.token_hex(24) for tenant in OWNERS}
    credentials = {"Seed__DemoPassword": secrets.token_hex(20) + "Aa1!"}
    history = required_history(baseline, complete)
    print("Dedicated rehearsal starting on three isolated databases", flush=True)
    with stack() as source:
        bootstrap(source, keys)
        source.migrate(old, credentials, "apply", "--seed")
        initialize_tenants(source, keys)
        source.migrate(old, credentials, "apply", "--seed")
        for name in TARGETS:
            command(source, name, f"""
                INSERT INTO audit."AuditRecords"
                    ("Id", "TenantId", "OccurredAtUtc", "ReceivedAtUtc", "Tags", "EventType", "Severity", "PayloadJson")
                VALUES (gen_random_uuid(), '{name}', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 0, 1, 2,
                        jsonb_build_object('scope', '{name}'));
            """.encode())
        reference = snapshot(source, keys, history)
        copies = backup(source)
        require(reference == snapshot(source, keys, history), "State changed during archive")
        print("Dedicated snapshot", json.dumps(reference, sort_keys=True), flush=True)

    try:
        with stack() as restored:
            restore(restored, copies, keys)
            require(reference == snapshot(restored, keys, history), "Restored data mismatch")
            for attempt in range(2):
                restored.migrate(new, credentials, "apply")
                require(reference == snapshot(restored, keys, history), "Candidate changed tenant data")
                print("Dedicated candidate pass", attempt + 1, flush=True)
            current = backup(restored)
        with stack() as recovered:
            restore(recovered, current, keys)
            require(reference == snapshot(recovered, keys, history), "Recovery state mismatch")
            recovered.migrate(new, credentials, "apply")
            require(reference == snapshot(recovered, keys, history), "Recovery replay mismatch")
            print("Dedicated candidate recovery passed", flush=True)
    finally:
        with stack() as rollback:
            restore(rollback, copies, keys)
            require(reference == snapshot(rollback, keys, history), "Rollback restoration mismatch")
            rollback.migrate(old, credentials, "apply")
            require(reference == snapshot(rollback, keys, history), "Old binary changed recovered data")
            print("Dedicated rollback passed", flush=True)
    print("Dedicated access checks, 59/47/47 histories, replay and recovery complete.", flush=True)
