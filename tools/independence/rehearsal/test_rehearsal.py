"""Offline contract tests. No Docker, database, package feed or network required."""

from copy import deepcopy
from dataclasses import replace
from io import StringIO
from contextlib import redirect_stdout
from pathlib import Path
import json
import sys
import unittest

from evidence import Backup, RehearsalError, canonical, compare, digest, external_counts, migrations, read_snapshot, report
from run import BASE, DB, POSTGRES, RUNTIME, RUSTFS, VALKEY, bootstrap, call, guard, image_args, verify_receipt

ROOT = Path(__file__).resolve().parents[3]
WORKFLOW = ROOT / ".github/workflows/ghayl-data-rehearsal.yml"
ENVIRONMENT = {
    "GITHUB_ACTIONS": "true", "RUNNER_ENVIRONMENT": "github-hosted", "RUNNER_OS": "Linux",
    "GITHUB_EVENT_NAME": "push", "GITHUB_REF": "refs/heads/codex/qa-rehearsal",
    "GITHUB_REPOSITORY": "GhaylStack/ghaylstack", "BASE_SHA": BASE, "CANDIDATE_SHA": "f" * 40,
}
SIDECAR = {
    "Ring": ["private-key-marker"],
    "Assets": [{"Key": name, "Type": "application/octet-stream", "Bytes": "file-marker"}
               for name in ("one", "two", "three")],
}


class MigrationReceiptTests(unittest.TestCase):
    old = Path("baseline")
    new = Path("candidate")
    identity = b"info: Verified the configured catalog identity.\n"
    done = b"Migration completed.\n"

    @staticmethod
    def record(name):
        return f"tenant-applied sha256={digest(name.encode())}\n".encode()

    def test_strict_issuer(self):
        receipt = f"[migrator] connected as role=postgres database={DB}\n[migrator] finished successfully.".encode()
        verify_receipt(self.old, receipt, ("seed-demo",))
        verify_receipt(self.new, self.identity + self.done, ("seed-demo",))
        for product, log in [(self.old, self.identity + self.done), (self.new, receipt), (Path("other"), receipt)]:
            with self.assertRaises(RehearsalError):
                verify_receipt(product, log, ("seed-demo",))

    def test_each_tenant_exactly_once(self):
        rows = [self.record(name) for name in ("globex", "root", "acme")]
        def check(items):
            verify_receipt(self.new, self.identity + b"".join(items) + self.done, ("apply",))
        check(rows)
        for bad in (rows[:-1], rows + rows[:1], rows[:2] + rows[:1], rows[:2] + [self.record("foreign")],
                    rows + [b"tenant-applied sha256=\n"]):
            with self.assertRaises(RehearsalError):
                check(bad)

    def test_single_tenant_completion_order(self):
        row = self.record("root")
        for args in (("apply", "--seed"), ("apply", "--tenant", "root")):
            verify_receipt(self.new, self.identity + row + self.done, args)
            for bad in (row + self.done, self.identity + row, self.identity + self.done + row,
                        self.identity + row + self.done * 2, self.identity + self.record("acme") + self.done):
                with self.assertRaises(RehearsalError):
                    verify_receipt(self.new, bad, args)

    def test_catalog_is_separate_from_tenant_work(self):
        from io import BytesIO
        from catalog_receipt import check
        live = b"info: GhaylStack.DbMigrator[1]\n      Verified the configured catalog identity.\n"
        check(BytesIO(live + self.done))
        check(BytesIO((live + self.done).replace(b"\n", b"\r\n")))
        for invalid in (live, self.done, live * 2 + self.done, live + self.done * 2,
                        live + self.record("root") + self.done, live + b"tenant-applied\n" + self.done,
                        live + b"[migrator] finished successfully.\n", b"untrusted " + self.identity + self.done,
                        live + b"\n" * (1024 * 1024) + self.done):
            with self.assertRaises(RehearsalError):
                check(BytesIO(invalid))

    def test_catalog_history_rejects_cross_owner_substitution(self):
        from unittest.mock import Mock, patch
        from run import Cluster, catalog_only
        folder = ROOT / "src/Host/GhaylStack.Migrations.PostgreSQL/MultiTenancy"
        expected = [path.name.removesuffix(".Designer.cs").encode() for path in folder.glob("*.Designer.cs")]
        self.assertEqual(len(expected), 6)
        tables = (b"tenant.Tenants\npublic.__EFMigrationsHistory\ntenant.TenantExpiryNotices\n"
                  b"tenant.TenantProvisioningSteps\ntenant.TenantThemes\ntenant.TenantProvisionings\n")
        rows = b"\n".join(expected)
        with patch("run.stack") as launch:
            clean = launch.return_value.__enter__.return_value = Mock(spec=Cluster)
            clean.sql.side_effect = [rows, tables, b"1\n"] * 2
            clean.root_subscription.return_value = "same"
            with redirect_stdout(StringIO()):
                catalog_only(self.new)
            self.assertEqual(clean.migrate.call_count, 2)
            for invocation in clean.migrate.call_args_list:
                self.assertEqual(invocation.args[2:], ("apply", "--catalog-only"))
            for invalid in ([b"\n".join(expected[1:] + [b"another owner"])],
                            [rows, tables + b"identity.Users\n"], [rows, tables, b"2\n"],
                            [rows, tables, b"1\n", rows, tables, b"1\n"]):
                clean.sql.side_effect = invalid
                clean.root_subscription.side_effect = ["first", "extended"]
                with self.assertRaises(RehearsalError):
                    catalog_only(self.new)

    def test_pending_counts(self):
        for number, empty in [(0, False), (13, True)]:
            line = f"Pending catalog migrations: {number}\n".encode()
            verify_receipt(self.new, line, ("list-pending",), empty=empty)
            for invalid, flag in ((line, not empty), (line * 2, empty), (line + self.record("root"), empty)):
                with self.assertRaises(RehearsalError):
                    verify_receipt(self.new, invalid, ("list-pending",), empty=flag)

    def test_second_application_cannot_extend_root_subscription(self):
        from unittest.mock import Mock, patch
        from run import Cluster
        with patch("run.stack") as launch:
            clean = launch.return_value.__enter__.return_value = Mock(spec=Cluster)
            clean.root_subscription.side_effect = ["original", "renewed"]
            with self.assertRaisesRegex(RehearsalError, "altered"):
                bootstrap(self.new)
            self.assertEqual(clean.root_subscription.call_count, 2)

    def test_inspection_cannot_provision_catalog(self):
        from unittest.mock import Mock, patch
        from run import Cluster
        with patch("run.stack") as launch:
            clean = launch.return_value.__enter__.return_value = Mock(spec=Cluster)
            clean.assert_absent.side_effect = [None, RehearsalError("created too early")]
            with self.assertRaisesRegex(RehearsalError, "too early"):
                bootstrap(self.new)
            launch.assert_called_once_with(empty=True)
            self.assertEqual([c[0] for c in clean.method_calls], ["assert_absent", "migrate", "assert_absent"])
            self.assertEqual(clean.migrate.call_args.args[2:], ("list-pending",))


class RunnerTests(unittest.TestCase):
    def test_seed_before_first_snapshot(self):
        from unittest.mock import patch
        from run import rehearse

        with patch("run.stack") as launch:
            source = launch.return_value.__enter__.return_value
            source.observe.side_effect = RehearsalError("stop after the first snapshot request")
            with self.assertRaisesRegex(RehearsalError, "first snapshot request"):
                rehearse("base", "subject", ["one"], "isolated-operator")
        self.assertEqual([c[0] for c in source.method_calls],
                         ["migrate", "migrate", "check_catalog", "probe", "observe"])
        self.assertEqual(source.probe.call_args.args[0::2], ("base", "seed"))
        self.assertEqual(source.observe.call_args.args[-1], "baseline")

    def test_matching_driver(self):
        self.assertEqual(guard(ENVIRONMENT, []), "f" * 40)

    def test_no_external_inputs(self):
        for name in ["PGHOST", "PGSERVICE", "PGPASSWORD", "POSTGRES_DB", "DatabaseOptions__ConnectionString",
                     "CachingOptions__Redis", "ConnectionStrings__Default", "RUSTFS_ACCESS_KEY",
                     "DATABASE_URL", "DOCKER_HOST", "DOCKER_CONTEXT", "GS_WEBHOOK_SNAPSHOT_PASSWORD",
                     "PGPASSFILE", "PGOPTIONS", "PGUSER", "PGSSLCERT", "PGSSLKEY"]:
            with self.subTest(name=name), self.assertRaises(RehearsalError):
                guard({**ENVIRONMENT, name: "untrusted"}, [])
        with self.assertRaises(RehearsalError):
            guard(ENVIRONMENT, ["--restore"])

    def test_local_or_wrong_revision(self):
        for key, value in [
            ("RUNNER_ENVIRONMENT", "self-hosted"), ("GITHUB_EVENT_NAME", "pull_request"),
            ("GITHUB_REF", "refs/heads/main"), ("GITHUB_REPOSITORY", "fork/repository"),
            ("BASE_SHA", "0" * 40), ("CANDIDATE_SHA", BASE), ("CANDIDATE_SHA", "main"),
        ]:
            with self.subTest(key=key), self.assertRaises(RehearsalError):
                guard({**ENVIRONMENT, key: value}, [])

    def test_private_subprocess_output(self):
        self.assertEqual(image_args({"PRIVATE": "sensitive"}), ["-e", "PRIVATE"])
        with self.assertRaises(RehearsalError) as failure:
            call([sys.executable, "-c", "import sys; print('sensitive'); sys.exit('sensitive')"])
        self.assertNotIn("sensitive", str(failure.exception))

    def test_pinned_workflow(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        self.assertIn("branches: [codex/qa-rehearsal]", workflow)
        self.assertIn("paths: ['.github/workflows/ghayl-data-rehearsal.yml']", workflow)
        self.assertIn("github.event.repository.private == false", workflow)
        self.assertIn("runs-on: ubuntu-latest", workflow)
        self.assertIn("contents: read", workflow)
        self.assertIn(f"BASE_SHA: '{BASE}'", workflow)
        from rotation import KIT
        from run import OLD_PROBE, PROBE_DIR
        self.assertEqual(workflow.count("persist-credentials: false"), 5)
        self.assertEqual(workflow.count("uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1"), 5)
        self.assertIn(f"ref: '{OLD_PROBE}'\n          path: previous-probe\n          persist-credentials: false\n          sparse-checkout: {PROBE_DIR}", workflow)
        self.assertIn(f"ref: '{KIT}'\n          path: operator\n          persist-credentials: false", workflow)
        self.assertEqual(workflow.count("path: operator"), 1)
        self.assertEqual(workflow.count("uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73"), 1)
        self.assertEqual(workflow.count("uses:"), 6)
        for forbidden in ["pull_request", "workflow_dispatch", "secrets.", "vars.", "environment:",
                          "upload-artifact", ": write", "self-hosted"]:
            self.assertNotIn(forbidden, workflow)

    def test_frozen_inputs(self):
        self.assertEqual(len(migrations(ROOT)), 59)
        for image, path in [
            (POSTGRES, "deploy/docker/postgres/Dockerfile"),
            (VALKEY, "deploy/docker/maintenance/Dockerfile"),
            (RUSTFS, "deploy/docker/maintenance/Dockerfile"),
            (RUNTIME, "src/Host/GhaylStack.DbMigrator/GhaylStack.DbMigrator.csproj"),
        ]:
            self.assertRegex(image, r"@sha256:[a-f0-9]{64}$")
            self.assertIn(image, (ROOT / path).read_text(encoding="utf-8"))


class BackupTests(unittest.TestCase):
    def test_corrupt_archive_or_sidecar(self):
        backup = Backup.capture(b"PGDMPfixture", canonical(SIDECAR))
        backup.verify()
        for key in ["database", "external"]:
            with self.subTest(key=key), self.assertRaises(RehearsalError):
                replace(backup, **{key: getattr(backup, key) + b"x"}).verify()
        self.assertNotIn("private-key-marker", repr(backup))

    def test_invalid_inventory(self):
        with self.assertRaises(RehearsalError):
            Backup.capture(b"text", canonical(SIDECAR))
        for copy in [{"Ring": []}, {"Assets": []}, {"Assets": SIDECAR["Assets"][:1] * 3}]:
            with self.subTest(field=next(iter(copy))), self.assertRaises(RehearsalError):
                external_counts(canonical({**SIDECAR, **copy}))


class SnapshotTests(unittest.TestCase):
    def setUp(self):
        self.rows = [
            ["engine", "180007", "i", "en-US-u-ka-shifted", "78.1", "UTF8"],
            ["migration", "first"], ["violation", "invalid indexes", 0],
            ["violation", "tenant role mismatch", 0], ["violation", "unvalidated constraints", 0],
            ["ddl", "column", "id"], ["ddl", "extension", "plpgsql"], ["ddl", "constraint", "pk"],
            ["ddl", "index", "UNIQUE"], ["sequence", "public.example", 1, False],
        ]
        for table in ["tenant.Tenants", "identity.Users", "identity.Roles", "identity.UserRoles",
                      "identity.RoleClaims", "webhooks.Subscriptions", "files.FileAssets", "audit.AuditRecords",
                      "public.__EFMigrationsHistory"]:
            hashes = [digest(bytes([i])) for i in range({"tenant.Tenants": 3, "public.__EFMigrationsHistory": 1}.get(table, 7))]
            self.rows.append(["table", table, len(hashes), hashes])
        self.reference = self.read(self.rows)

    def read(self, rows):
        result = read_snapshot(b"\n".join(map(canonical, rows)), ["first"])
        result["external"] = digest(canonical(SIDECAR))
        result["external_counts"] = external_counts(canonical(SIDECAR))
        return result

    def test_order_does_not_change_identity(self):
        rows = deepcopy(self.rows)
        rows[-2][-1].reverse()
        compare(self.reference, self.read(reversed(rows)))

    def test_fail_closed(self):
        for index, field, value in [
            (0, 1, "180006"), (0, 3, "en-US"), (1, 1, "missing"), (2, 2, 1), (3, 2, 1), (4, 2, 1),
            (-2, 2, 3), (-2, 1, "other.Table"),
        ]:
            rows = deepcopy(self.rows)
            rows[index][field] = value
            with self.subTest(index=index, field=field), self.assertRaises(RehearsalError):
                self.read(rows)

    def test_digest_drift_even_if_counts_match(self):
        for index, field, value in [(8, 2, "NONUNIQUE"), (9, 3, True), (-2, 3, ["e" * 64] * 7)]:
            rows = deepcopy(self.rows)
            rows[index][field] = value
            with self.subTest(index=index), self.assertRaises(RehearsalError):
                compare(self.reference, self.read(rows))
        with self.assertRaises(RehearsalError):
            compare(self.reference, {**self.reference, "external": digest(b"changed")})

    def test_only_aggregate_evidence_logged(self):
        stream = StringIO()
        with redirect_stdout(stream):
            report("stage", self.reference)
        line = stream.getvalue()
        self.assertNotIn("file-marker", line)
        self.assertNotIn("private-key-marker", line)
        self.assertNotIn(digest(bytes([0])), line)
        self.assertEqual(json.loads(line.split(" ", 1)[1])["objects"], 3)
