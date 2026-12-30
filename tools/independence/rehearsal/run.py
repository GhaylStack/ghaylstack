"""Run on the public, disposable rehearsal runner only. No connection or backup inputs."""

from contextlib import contextmanager
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile
import time

from evidence import Backup, RehearsalError, compare, digest, external_counts, migrations, read_snapshot, report, require
from rotation import DB, KIT, rotation_only, transfer
from native_schema import check_copy
from dedicated import exercise as dedicated_rehearsal

HERE = Path(__file__).resolve().parent
OLD_PROBE = "5b645006324d1d860482f0ff0ea4dac02baeb887"
OLD_TREE = "1a26a862f8556cd54e9fda7ede32b046053b8340"
PROBE_DIR = "tools/independence/rehearsal/probe"
BASE = "8ba1565bdec4e6360fae0c0ca2978efc185b7490"
MIGRATOR = "GhaylStack.DbMigrator"
# Upstream image digests from the frozen deployment files and DbMigrator project.
POSTGRES = "postgres:18.7-alpine@sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71"
VALKEY = "valkey/valkey:9.2.1-alpine@sha256:89a978dab433c98ba6dfcd06cb94a8adb57ccc465306d35e4e03bd3ce5083b66"
RUSTFS = "rustfs/rustfs:1.0.7@sha256:69bd3c4d8d79b74723bfd68c9fbd9085155d4d4b44a5a136d87502f3075cc68c"
RUNTIME = "mcr.microsoft.com/dotnet/aspnet:11.0.1-resolute@sha256:ec42ae2b180bd5ac1bb71d9aa746edacde13428a75ebc4d859917742a63edc30"


def guard(environment, args):
    for name, value in {
        "GITHUB_ACTIONS": "true", "RUNNER_ENVIRONMENT": "github-hosted", "RUNNER_OS": "Linux",
        "GITHUB_EVENT_NAME": "push", "GITHUB_REF": "refs/heads/codex/qa-rehearsal", "BASE_SHA": BASE,
    }.items():
        require(environment.get(name) == value, "Expected the dedicated public CI job")
    require(environment.get("GITHUB_REPOSITORY", "").lower() == "ghaylstack/ghaylstack", "Unexpected repository")
    require(not args and not any(name.upper().startswith((
        "DATABASEOPTIONS", "CONNECTIONSTRINGS", "PGHOST", "PGPORT", "PGSERVICE", "PGDATABASE", "PGPASSWORD",
        "POSTGRES_", "DATABASE_URL", "DOCKER_HOST", "DOCKER_CONTEXT", "RUSTFS_", "CACHINGOPTIONS",
        "GS_WEBHOOK_", "PGPASS", "PGUSER", "PGOPTIONS", "PGSSLCERT", "PGSSLKEY",
    )) for name in environment), "No arguments or external connection settings accepted")
    candidate = environment.get("CANDIDATE_SHA", "")
    require(re.fullmatch("[0-9a-f]{40}", candidate) and candidate != BASE, "Pin a distinct full candidate SHA")
    return candidate


def call(command, *, stdin=b"", env=None, timeout=180, label="command"):
    # No shell. No inherited credentials forwarded to a container. Never interpolate
    # stderr, stdout, exception text, backup bytes or process environments into logs.
    result = subprocess.run(command, input=stdin, capture_output=True, env=env, timeout=timeout)
    if result.returncode:
        code = re.search(rb"^(?:ERROR:\s+|FATAL:\s+)([0-9A-Z]{5})\s*$", result.stderr, re.MULTILINE)
        detail = f" (SQLSTATE {code[1].decode()})" if code else ""
        if result.stderr.strip() in {b"InvalidDataException", b"AmazonS3Exception", b"NpgsqlException",
                                    b"PostgresException", b"CryptographicException", b"RedisConnectionException"}:
            detail = f" ({result.stderr.strip().decode()})"
        raise RehearsalError(f"{label} failed with exit {result.returncode}{detail}")
    return result.stdout


def docker(*args, variables=None, **kwargs):
    environment = {"PATH": os.environ["PATH"], "HOME": os.environ["HOME"], **(variables or {})}
    return call(["/usr/bin/docker", "--host", "unix:///var/run/docker.sock", *args], env=environment, **kwargs)


def image_args(variables):
    # -e NAME, never -e NAME=value. Values are freshly generated for this process.
    return [arg for name in variables for arg in ("-e", name)]


def check_revision(root, expected):
    actual = call(["git", "-C", root, "rev-parse", "HEAD"]).decode().strip()
    require(expected == actual and re.fullmatch("[0-9a-f]{40}", actual), "Checkout revision mismatch")
    require(not call(["git", "-C", root, "status", "--porcelain"]), "Unclean source checkout")
    print(root.name, actual, flush=True)


def probe_build(root, baseline):
    """Bind a probe to its product before publishing or generating any test data."""
    require(root.name == ("baseline" if baseline else "candidate"), "Probe product mismatch")
    if not baseline:
        return [HERE / "probe/Probe.csproj"]
    old = root.parent / "previous-probe"
    check_revision(old, OLD_PROBE)
    tree = call(["git", "-C", old, "rev-parse", "HEAD:" + PROBE_DIR]).decode().strip()
    require(tree == OLD_TREE, "Unexpected historical probe tree")
    folder = old / PROBE_DIR
    require(folder.resolve() == folder.absolute() and
            {item.name for item in folder.iterdir()} == {"Probe.cs", "Probe.csproj"} and
            all(item.is_file() and not item.is_symlink() for item in folder.iterdir()),
            "Unexpected historical probe inputs")
    return [folder / "Probe.csproj", "-p:PreviousInstallation=true"]


def build(root, product, baseline=False):
    probe = probe_build(root, baseline)
    project = root / "src/Host" / MIGRATOR / (MIGRATOR + ".csproj")
    command = ["dotnet", "publish", project, "-c", "Release", "-o", product, "--nologo", "-v:minimal"]
    print("Building", root.name, flush=True)
    # No test data or credentials have been generated at build time.
    result = subprocess.run(command, capture_output=True, timeout=900)
    if result.returncode and baseline and b"NU1903" in result.stdout + result.stderr:
        print("Frozen baseline only: retrying with NU1903 visible as a warning", flush=True)
        result = subprocess.run([*command, "-p:WarningsNotAsErrors=NU1903"], capture_output=True, timeout=900)
    if result.returncode:
        codes = sorted(set(re.findall(rb"\b[A-Z]{2,6}[0-9]{3,5}\b", result.stdout + result.stderr)))
        raise RehearsalError("Publish failed: " + ", ".join(c.decode() for c in codes[:20]))
    subprocess.run(["dotnet", "build", *probe, "-c", "Release",
                    "--artifacts-path", product.parent / (root.name + "-probe"), "-o", product,
                    f"-p:Product={product}", "--nologo", "-v:minimal"], check=True, timeout=300)
    for library in (MIGRATOR, "GhaylStack.Migrations.PostgreSQL", "Probe"):
        print(root.name, library, digest((product / (library + ".dll")).read_bytes()), flush=True)


def wait_for(container, command, label):
    for _ in range(45):
        try:
            docker("exec", container, *command, label=label, timeout=10)
            return
        except RehearsalError:
            time.sleep(1)
    raise RehearsalError(label + " readiness timeout")


def verify_receipt(product, result, args, *, empty=False):
    """Require the evidence produced by the actual pinned binary for this operation."""
    if product.name == "baseline":
        require(f"[migrator] connected as role=postgres database={DB}".encode() in result
                and b"[migrator] finished successfully." in result, "Missing baseline completion proof")
        if args == ("apply",):
            for name in ("acme", "globex", "root"):
                require(f"[{name}] migrating".encode() in result, "Missing baseline tenant pass")
        return
    require(product.name == "candidate", "Unknown migration product")
    lines = [line.strip() for line in result.splitlines()]
    receipts = sorted(line for line in lines if line.startswith(b"tenant-applied"))
    if args == ("list-pending",):
        counts = [line for line in lines if line.startswith(b"Pending catalog migrations:")]
        require(len(counts) == 1 and not receipts, "Unexpected inspection receipt")
        if empty:
            require(re.fullmatch(rb"Pending catalog migrations: [1-9][0-9]*", counts[0]), "No pending migrations")
        else:
            require(counts[0] == b"Pending catalog migrations: 0", "Unexpected pending migrations")
        return
    identities = [line for line in lines if line.removeprefix(b"info: ") == b"Verified the configured catalog identity."]
    require(not empty and len(identities) == 1
            and lines.count(b"Migration completed.") == 1, "Missing candidate completion proof")
    names = {("apply", "--seed"): ("root",), ("seed-demo",): (), ("apply", "--catalog-only"): (),
             ("apply",): ("acme", "globex", "root"), ("apply", "--tenant", "root"): ("root",)}
    require(args in names, "Unexpected operation")
    expected = sorted(("tenant-applied sha256=" + digest(name.encode())).encode() for name in names[args])
    require(receipts == expected, "Unexpected tenant receipt set")
    require(not receipts or lines.index(b"Migration completed.") > max(lines.index(row) for row in receipts),
            "Completion preceded a tenant application")


@contextmanager
def stack(*, empty=False):
    # A distinct PostgreSQL cluster, Valkey store, RustFS bucket and loopback
    # namespace for *each* restore. Never reuse ports, volumes or external services.
    password = secrets.token_hex(24)
    storage = {"RUSTFS_ACCESS_KEY": secrets.token_hex(10), "RUSTFS_SECRET_KEY": secrets.token_hex(20)}
    pg = {
        "POSTGRES_PASSWORD": password, "POSTGRES_DB": "postgres" if empty else DB,
        "POSTGRES_INITDB_ARGS": "--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted"
    }
    ids = []

    def start(image, network, variables):
        output = docker("run", "-d", "--pull=never", "--network", network, "--log-driver=none",
                        *image_args(variables), image, variables=variables, label="Start " + image.split("@")[0])
        identifier = output.decode().strip()
        require(re.fullmatch("[a-f0-9]{64}", identifier), "Unexpected local container identifier")
        ids.append(identifier)
        return identifier

    try:
        server = start(POSTGRES, "none", pg)
        network = "container:" + server
        cache = start(VALKEY, network, {})
        start(RUSTFS, network, storage)
        wait_for(server, ["pg_isready", "-h", "127.0.0.1", "-U", "postgres", "-d", pg["POSTGRES_DB"]], "Postgres")
        wait_for(cache, ["valkey-cli", "ping"], "Valkey")
        wait_for(server, ["busybox", "wget", "-q", "-O", "-", "http://127.0.0.1:9000/health"], "RustFS")
        yield Cluster(server, password, storage)
    finally:
        failed = False
        for identifier in reversed(ids):
            try:
                docker("rm", "--force", "--volumes", identifier, label="Clean up disposable container")
            except (RehearsalError, subprocess.TimeoutExpired):
                failed = True
        require(not failed, "Disposable container cleanup incomplete")

class Cluster:
    def __init__(self, server, password, storage):
        self.server = server
        self.password = password
        self.storage = storage

    def pg(self, *args, stdin=b""):
        return docker("exec", "-i", self.server, *args, stdin=stdin, label=args[0])

    def sql(self, sql):
        return self.pg("psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=sqlstate",
                       "-U", "postgres", "-d", DB, stdin=sql)

    def check_catalog(self):
        # Even in the sealed namespace, refuse to follow per-tenant connection strings.
        result = self.sql(b"""
            SELECT count(*) = 3 AND bool_and("Id" IN ('acme','globex','root')
                                             AND "ConnectionString" = '')
            FROM tenant."Tenants";
        """)
        require(result.strip() == b"t", "Expected only the three shared-database fixtures")

    def invoke(self, product, args, variables, label, stdin=b"", *, operator=False):
        identity = f"{os.getuid()}:{os.getgid()}" if operator else "1654:1654"
        return docker("run", "--rm", "-i", "--pull=never", "--log-driver=none",
                      "--network", "container:" + self.server, "--cap-drop=ALL", "--security-opt=no-new-privileges",
                      "--user", identity, "--workdir", "/app",
                      "--mount", f"type=bind,src={product},dst=/app,readonly",
                      *image_args(variables), RUNTIME, "dotnet", *args,
                      variables=variables, stdin=stdin, label=label, timeout=300)

    def root_subscription(self):
        # Never export the tenant row. Keep only a local fingerprint for the subsequent comparison.
        expiry = self.sql(b"""
            SELECT extract(epoch FROM "ValidUpto") FROM tenant."Tenants"
            WHERE "Id"='root' AND "IsActive" AND "ConnectionString"=''
              AND "ValidUpto" BETWEEN now() + interval '364 days' AND now() + interval '367 days';
        """).strip()
        require(re.fullmatch(rb"[0-9]+(?:\.[0-9]+)?", expiry), "Expected an active licensed root")
        return digest(expiry)

    def assert_absent(self):
        require(re.fullmatch("[a-z_]+", DB), "Unexpected rehearsal name")
        present = self.pg("psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "postgres",
                          stdin=f"SELECT count(*) FROM pg_database WHERE datname='{DB}';".encode())
        require(present.strip() == b"0", "Catalog exists before provisioning")

    def migrate(self, product, credentials, *args, empty=False):
        print(product.name, MIGRATOR, *args, flush=True)
        connection = f"Host=127.0.0.1;Port=5432;Database={DB};Username=postgres;Password={self.password}"
        variables = {
            "DOTNET_ENVIRONMENT": "Development",
            "DatabaseOptions__ConnectionString": connection, "DatabaseOptions__Provider": "POSTGRESQL",
            "DatabaseOptions__MigrationsAssembly": "GhaylStack.Migrations.PostgreSQL",
            "CachingOptions__Redis": "127.0.0.1:6379", "CachingOptions__KeyPrefix": "rehearsal",
            "Seed__DemoPassword": credentials["Seed__DemoPassword"],
            "Seed__DefaultAdminPassword": credentials["Seed__DemoPassword"],
        }
        require(product.name in ("baseline", "candidate"), "Unrecognized executable")
        if product.name == "candidate":
            variables["Migration__TenantReceipts"] = "true"
        result = self.invoke(product, [MIGRATOR + ".dll", *args], variables, "DbMigrator " + args[0])
        verify_receipt(product, result, args, empty=empty)

    def probe(self, product, credentials, action, data=b""):
        args = ["exec", "--depsfile", MIGRATOR + ".deps.json",
                "--runtimeconfig", MIGRATOR + ".runtimeconfig.json", "Probe.dll", action]
        variables = {**self.storage, **credentials, "POSTGRES_PASSWORD": self.password}
        return self.invoke(product, args, variables, "Recovery probe " + action, data)

    def observe(self, product, credentials, expected, phase):
        self.check_catalog()
        data = read_snapshot(self.sql((HERE / "snapshot.sql").read_bytes()), expected)
        sidecar = self.probe(product, credentials, "verify")
        data["external"] = digest(sidecar)
        data["external_counts"] = external_counts(sidecar)
        report(phase, data)
        return data, sidecar

    def backup(self, sidecar):
        archive = self.pg("pg_dump", "-U", "postgres", "--format=custom", "--dbname", DB)
        result = Backup.capture(archive, sidecar)
        print("Archive", len(archive), "bytes SHA-256", result.database_hash,
              "key ring and objects SHA-256", result.external_hash, flush=True)
        return result

    def restore(self, backup, product, credentials):
        backup.verify()
        empty = self.sql(b"""
            SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r','p','S') AND n.nspname !~ '^(pg_|information_schema$)';
        """)
        require(empty.strip() == b"0", "Refuse to restore over an existing database")
        self.pg("pg_restore", "-U", "postgres", "--single-transaction", "--exit-on-error",
                "--dbname", DB, stdin=backup.database)
        self.check_catalog()
        self.probe(product, credentials, "restore", backup.external)


def rehearse(old, new, expected, operator):
    credentials = {"Seed__DemoPassword": secrets.token_hex(20) + "Aa1!", "WITNESS": secrets.token_hex(28)}
    with stack() as source:
        source.migrate(old, credentials, "apply", "--seed")
        source.migrate(old, credentials, "seed-demo")
        source.check_catalog()
        source.probe(old, credentials, "seed")
        reference, files = source.observe(old, credentials, expected, "baseline")
        backup = source.backup(files)
        compare(reference, source.observe(old, credentials, expected, "after backup")[0])

    # Exercise rollback even if the candidate fails, then propagate the original failure.
    try:
        with stack() as target:
            target.restore(backup, old, credentials)
            compare(reference, target.observe(old, credentials, expected, "restored before upgrade")[0])
            original, changed = transfer(target, operator, backup.external)
            check_copy(target, Path(os.environ["GITHUB_WORKSPACE"]) / "candidate")
            phase = target.probe(new, credentials, "inspect").strip()
            approved = {b"session", b"history", b"physical", b"timing", b"pending", b"other", b"complete"}
            require(phase in approved, "Missing schema receipt")
            require(phase == b"complete", "Read-only operator preflight refused at " + phase.decode("ascii"))
            print("Native restored-copy inspection completed.", flush=True)
            target.migrate(new, credentials, "apply")
            candidate, files = target.observe(new, credentials, expected, "upgraded")
            rotation_only(reference, candidate, original, changed)
            target.migrate(new, credentials, "apply")
            observed, files = target.observe(new, credentials, expected, "second apply")
            compare(candidate, observed)
            upgraded = target.backup(files)

        with stack() as recovered:
            recovered.restore(upgraded, new, credentials)
            compare(candidate, recovered.observe(new, credentials, expected, "candidate recovery")[0])
            current, reversed_rows = transfer(recovered, operator, upgraded.external, reverse=True)
            require(current == changed, "Restored ciphertext differs from conversion output")
            restored, _ = recovered.observe(old, credentials, expected, "operator rollback")
            rotation_only(candidate, restored, current, reversed_rows)
    finally:
        with stack() as rolled_back:
            rolled_back.restore(backup, old, credentials)
            compare(reference, rolled_back.observe(old, credentials, expected, "rollback before old binary")[0])
            rolled_back.migrate(old, credentials, "apply")
            compare(reference, rolled_back.observe(old, credentials, expected, "rollback after old binary")[0])
    print("Shared-database rehearsal complete. No writes were admitted after the baseline freeze.", flush=True)


def catalog_only(product):
    """Exercise the container smoke operation twice on a separate empty cluster."""
    directory = HERE.parents[2] / "src/Host/GhaylStack.Migrations.PostgreSQL/MultiTenancy"
    expected = sorted(path.name.removesuffix(".Designer.cs").encode()
                      for path in directory.glob("*.Designer.cs"))
    require(len(expected) == 6, "Catalog history changed. Review each owner before proceeding")
    credentials = {"Seed__DemoPassword": secrets.token_hex(20) + "Aa1!"}
    with stack(empty=True) as clean:
        clean.assert_absent()
        first = None
        for _ in range(2):
            clean.migrate(product, credentials, "apply", "--catalog-only")
            rows = clean.sql(b'SELECT "MigrationId" FROM public."__EFMigrationsHistory";')
            require(sorted(rows.splitlines()) == expected, "Unexpected catalog migration identity")
            tables = clean.sql(b"""
                SELECT schemaname || '.' || tablename FROM pg_catalog.pg_tables
                WHERE schemaname NOT IN ('pg_catalog', 'information_schema')
                  AND schemaname NOT LIKE 'pg_toast%';
            """)
            require(sorted(tables.splitlines()) == [
                b"public.__EFMigrationsHistory", b"tenant.TenantExpiryNotices", b"tenant.TenantProvisioningSteps",
                b"tenant.TenantProvisionings", b"tenant.TenantThemes", b"tenant.Tenants"
            ], "Catalog-only run touched an unexpected table")
            require(clean.sql(b'SELECT count(*) FROM tenant."Tenants";').strip() == b"1",
                    "Unexpected catalog population")
            current = clean.root_subscription()
            require(first is None or first == current, "Repeated catalog application changed root validity")
            first = current
    print("Catalog-only apply verified twice on a separate empty cluster.", flush=True)


def bootstrap(product):
    credentials = {"Seed__DemoPassword": secrets.token_hex(20) + "Aa1!"}
    with stack(empty=True) as clean:
        clean.assert_absent()
        clean.migrate(product, credentials, "list-pending", empty=True)
        clean.assert_absent()
        clean.migrate(product, credentials, "apply", "--seed")
        subscription = clean.root_subscription()
        clean.migrate(product, credentials, "seed-demo")
        clean.check_catalog()
        clean.migrate(product, credentials, "apply", "--tenant", "root")
        clean.migrate(product, credentials, "apply")
        clean.migrate(product, credentials, "list-pending")
        clean.check_catalog()
        require(clean.root_subscription() == subscription, "Provisioning altered the root subscription")
    print("Fresh catalog inspection, bootstrap and scoped apply completed.", flush=True)


def main():
    candidate = guard(os.environ, sys.argv[1:])
    workspace = Path(os.environ["GITHUB_WORKSPACE"])
    check_revision(workspace / "driver", os.environ["GITHUB_SHA"])
    check_revision(workspace / "baseline", BASE)
    check_revision(workspace / "candidate", candidate)
    check_revision(workspace / "operator", KIT)
    expected = migrations(workspace / "baseline")
    require(expected == migrations(workspace / "candidate"), "Migration inventory changed. Review the contract first")
    trees = [call(["git", "-C", workspace / revision, "rev-parse",
                   "HEAD:src/Host/GhaylStack.Migrations.PostgreSQL"]) for revision in ("baseline", "candidate")]
    require(trees[0] == trees[1], "Migration project changed. Review the contract first")
    with tempfile.TemporaryDirectory(dir=os.environ["RUNNER_TEMP"]) as directory:
        old, new = Path(directory) / "baseline", Path(directory) / "candidate"
        build(workspace / "baseline", old, baseline=True)
        build(workspace / "candidate", new)
        operator = Path(directory) / "operator"
        kit = workspace / "operator/tools/compatibility/webhook-v1/GhaylStack.WebhookUpgrade.csproj"
        subprocess.run(["dotnet", "publish", kit, "-c", "Release", "-o", operator, "--nologo",
                        "-v:minimal"], check=True, timeout=300)
        print("Webhook operator", KIT, digest((operator / "GhaylStack.WebhookUpgrade.dll").read_bytes()), flush=True)
        for image in (POSTGRES, VALKEY, RUSTFS, RUNTIME):
            print("Pulling", image, flush=True)
            docker("pull", image, label="Fetch pinned image", timeout=300)
        rehearse(old, new, expected, operator)
        bootstrap(new)
        catalog_only(new)
        dedicated_rehearsal(stack, old, new, workspace / "baseline", expected)


if __name__ == "__main__":
    try:
        main()
    except RehearsalError as error:
        print("Rehearsal stopped:", error, file=sys.stderr)
        sys.exit(1)
    except Exception as error:
        print("Rehearsal stopped:", type(error).__name__, file=sys.stderr)
        sys.exit(1)
