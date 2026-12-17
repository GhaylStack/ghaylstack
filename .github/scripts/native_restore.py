"""Compare a generated synthetic database with an isolated same-image restore."""

import hashlib
import json
import re
import secrets
import subprocess
import time

LABEL = "ghayl.r3.restore"
TABLES = (
    "Users",
    "Roles",
    "RoleClaims",
    "Groups",
    "UserRoles",
    "UserGroups",
    "GroupRoles",
)
SOCKET = ["-h", "/var/run/postgresql", "-U", "postgres", "-w"]
READ = ["--user", "postgres", "--env", "PGOPTIONS=-c default_transaction_read_only=on"]
INIT = (
    "--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted"
)


def need(ok, what):
    if not ok:
        raise RuntimeError(what)


def docker(*args, data=None, timeout=120):
    # Never include raw CLI errors, SQL rows, credentials or archive contents in evidence.
    try:
        proc = subprocess.run(
            ["docker", *args], input=data, capture_output=True, timeout=timeout
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise RuntimeError("docker " + args[0] + " " + type(exc).__name__) from None
    if proc.returncode:
        raise RuntimeError("docker " + args[0] + " exited " + str(proc.returncode))
    return proc.stdout


def lines(*args):
    return docker(*args).decode().strip().splitlines()


def one(*args):
    values = lines(*args)
    need(len(values) == 1, "expected exactly one scoped result")
    return values[0]


def inspect(cid, fmt):
    return one("container", "inspect", "--format", fmt, cid)


def query(cid, db, sql):
    return lines(
        "exec",
        *READ,
        cid,
        "psql",
        *SOCKET,
        "-XAt",
        "-v",
        "ON_ERROR_STOP=1",
        "-d",
        db,
        "-c",
        sql,
    )


def source_for(prefix):
    # Aspire prefixes the data volume. The container name itself may be generated.
    volume = prefix + "-postgres18-alpine-data"
    cid = one("ps", "--no-trunc", "--filter", "volume=" + volume, "--format", "{{.ID}}")
    need(re.fullmatch("[a-f0-9]{64}", cid), "invalid source id")
    mounts = json.loads(inspect(cid, "{{json .Mounts}}"))
    matches = [
        m for m in mounts if m.get("Type") == "volume" and m.get("Name") == volume
    ]
    need(
        len(matches) == 1
        and matches[0]["Destination"].startswith("/var/lib/postgresql"),
        "exact replay data mount absent",
    )
    return cid


def schema(cid, db):
    sql = docker(
        "exec",
        *READ,
        cid,
        "pg_dump",
        *SOCKET,
        "-d",
        db,
        "--schema-only",
        "--no-owner",
        "--no-acl",
    )
    stable = b"\n".join(
        line
        for line in sql.splitlines()
        if not line.startswith((b"\\restrict ", b"\\unrestrict "))
    )
    return hashlib.sha256(stable).hexdigest()


def snapshot(cid, db):
    need(query(cid, db, "SHOW transaction_read_only") == ["on"], "read-only guard")
    tables = query(
        cid,
        db,
        """SELECT schemaname||'.'||tablename FROM pg_tables
        WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1""",
    )
    need(all("identity." + t in tables for t in TABLES), "missing Identity table")
    history = [t for t in tables if t.lower().endswith("migrationshistory")]
    need(history, "migration history unavailable")
    counts, sets, parts = {}, {}, []
    selected = ["identity." + t for t in TABLES] + history
    for t in selected:
        need(
            re.fullmatch(r"[A-Za-z0-9_]+\.[A-Za-z0-9_]+", t),
            "unexpected table identifier",
        )
        ident = '"' + t.replace(".", '"."') + '"'
        if t == "identity.Users":
            parts.append("SELECT count(*)::text FROM " + ident)
        else:
            parts.append(
                "SELECT coalesce(json_agg(to_jsonb(r))::text, '[]') FROM "
                + ident
                + " AS r"
            )
    results = query(cid, db, ";".join(parts))
    need(len(results) == len(selected), "incomplete table snapshot")
    for t, value in zip(selected, results):
        if t == "identity.Users":
            counts[t] = int(value)
            continue
        rows = sorted(json.dumps(row, sort_keys=True) for row in json.loads(value))
        counts[t] = len(rows)
        sets[t] = hashlib.sha256(json.dumps(rows).encode()).digest()
    return {
        "schema_sha256": schema(cid, db),
        "table_count": len(tables),
        "table_names_sha256": hashlib.sha256(json.dumps(tables).encode()).hexdigest(),
        "counts": counts,
    }, sets


def owned_container(name, run):
    ids = lines(
        "ps",
        "-a",
        "--no-trunc",
        "--filter",
        "name=^/" + name + "$",
        "--filter",
        "label=" + LABEL + "=" + run,
        "--format",
        "{{.ID}}",
    )
    need(len(ids) <= 1, "ambiguous restore ownership")
    return ids[0] if ids else None


def owned_volume(volume, run):
    return volume in lines(
        "volume",
        "ls",
        "--filter",
        "label=" + LABEL + "=" + run,
        "--format",
        "{{.Name}}",
    )


def cleanup(name, volume, run):
    cid = owned_container(name, run)
    if cid:
        docker("rm", "-f", "-v", cid)
    if owned_volume(volume, run):
        docker("volume", "rm", volume)
    need(
        not owned_container(name, run) and not owned_volume(volume, run),
        "cleanup incomplete",
    )


def verify_restore(prefix):
    need(re.fullmatch(r"r3s01-[a-f0-9]{10}", prefix), "invalid replay prefix")
    run = secrets.token_hex(12)
    name = "native-restore-" + run
    volume = name + "-data"
    label = LABEL + "=" + run
    try:
        src = source_for(prefix)
        image = inspect(src, "{{.Image}}")
        need(re.fullmatch("sha256:[a-f0-9]{64}", image), "immutable image id")
        version = query(src, "postgres", "SHOW server_version_num")[0]
        need(version.startswith("18"), "expected PostgreSQL 18")
        dbs = query(
            src,
            "postgres",
            "SELECT datname FROM pg_database WHERE NOT datistemplate AND datname <> 'postgres'",
        )
        need(
            len(dbs) == 1 and re.fullmatch("[A-Za-z0-9_-]+", dbs[0]),
            "expected one app database",
        )
        db = dbs[0]
        before, grants = snapshot(src, db)
        need(
            before["counts"]["identity.Users"] > 0
            and before["counts"]["identity.Roles"] > 0,
            "synthetic Identity fixtures absent",
        )
        print("PostgreSQL", version, "image", image)
        archive = docker(
            "exec",
            *READ,
            src,
            "pg_dump",
            *SOCKET,
            "-d",
            db,
            "--format=custom",
            "--no-owner",
            "--no-acl",
            timeout=300,
        )
        need(archive.startswith(b"PGDMP"), "invalid archive")
        print("Source measurements and dump complete", flush=True)
        docker("volume", "create", "--label", label, volume)
        need(owned_volume(volume, run), "restore volume ownership")
        # No published ports. A transient password stays inside the container.
        boot = (
            'export POSTGRES_PASSWORD="$(head -c 48 /dev/urandom | base64)"\n'
            "exec docker-entrypoint.sh postgres -c listen_addresses="
        )
        target = one(
            "run",
            "--pull=never",
            "--detach",
            "--network=none",
            "--name",
            name,
            "--label",
            label,
            "--mount",
            "type=volume,source=" + volume + ",target=/var/lib/postgresql",
            "--env",
            "POSTGRES_INITDB_ARGS=" + INIT,
            "--entrypoint",
            "sh",
            image,
            "-ec",
            boot,
        )
        need(target == owned_container(name, run) and target != src, "restore identity")
        need(
            inspect(target, "{{.Image}}") == image
            and inspect(target, "{{.HostConfig.NetworkMode}}") == "none",
            "restore image or isolation mismatch",
        )
        deadline = time.monotonic() + 600
        while time.monotonic() < deadline:
            try:
                if one("exec", target, "cat", "/proc/1/comm") == "postgres" and query(
                    target, "postgres", "SELECT 1"
                ) == ["1"]:
                    break
            except RuntimeError:
                pass
            time.sleep(1)
        else:
            raise RuntimeError("restore database readiness timeout")
        docker("exec", "--user", "postgres", target, "createdb", *SOCKET, db)
        docker(
            "exec",
            "-i",
            "--user",
            "postgres",
            target,
            "pg_restore",
            *SOCKET,
            "-d",
            db,
            "--single-transaction",
            "--exit-on-error",
            "--no-owner",
            "--no-acl",
            data=archive,
            timeout=300,
        )
        del archive
        after, restored_grants = snapshot(target, db)
        need(
            before == after and grants == restored_grants, "restore comparison mismatch"
        )
        need(source_for(prefix) == src, "source changed")
        print(
            "PASS isolated transactional restore, schema",
            before["schema_sha256"],
            "tables",
            before["table_count"],
            "Identity and migration counts",
            before["counts"],
        )
    finally:
        cleanup(name, volume, run)
        print("Verified cleanup of isolated restore container and volume")
