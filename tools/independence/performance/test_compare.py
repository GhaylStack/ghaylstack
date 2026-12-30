"""Deterministic guards. Fixture numbers in these tests are never benchmark evidence."""
import contextlib
import io
import json
import os
import tempfile
from pathlib import Path
import unittest
from unittest.mock import patch

import compare


def fixture():
    rows = []
    for name, batch in compare.CASES.items():
        rows.append(dict(name=name, batch=batch, operations=1000 * batch, elapsed_ticks=1000 * batch,
                         p50_us=1, p95_us=1, p99_us=1, ops_s=1_000_000, allocated_bytes=0, alloc_B_op=0,
                         live_start_B=1000, live_end_B=1000, rss_start_B=1500, rss_end_B=1500,
                         process_peak_B=1600, collections=[0, 0, 0]))
    return dict(framework=".NET 11", arch="X64", processors=2, server_gc=True, frequency=1_000_000,
                warmup=256, samples=1000, catalog_size=32, bodies_sha256="A" * 64, rows=rows)


class MeasurementGuards(unittest.TestCase):
    def test_restore_always_requires_the_complete_audit(self):
        for public in (True, False):
            with self.subTest(public=public), tempfile.TemporaryDirectory() as scratch:
                target = Path(scratch)
                with patch.object(compare.subprocess, 'run') as runner, patch.object(
                        compare.subprocess, 'check_output', return_value="11.0.101"):
                    compare.build(target, public, compare.BASE)
                self.assertEqual(2, runner.call_count)
                restore, build = runner.call_args_list
                self.assertEqual(restore.args[0][:2], ['dotnet', 'restore'])
                for flag in ('-p:NuGetAudit=true', '-p:NuGetAuditMode=all', '-p:NuGetAuditLevel=low', '-warnaserror'):
                    self.assertIn(flag, restore.args[0])
                self.assertTrue(restore.kwargs['check'])
                self.assertIn('--no-restore', build.args[0])
                self.assertEqual("false", restore.kwargs['env']['DOTNET_GENERATE_ASPNET_CERTIFICATE'])
                self.assertEqual(public, "api.nuget.org" in (target / "probe.config").read_text(encoding='utf-8'))

    def test_commit_rejects_aliases_rev_syntax_and_options(self):
        for ref in ["HEAD", "8ba1565", "0" * 39, "-h", "b" * 40 + "^", "f" * 40 + "\n"]:
            with self.subTest(ref=ref), self.assertRaises(ValueError):
                compare.commit(ref)

    def test_child_environment_isolated(self):
        injected = {k: "fixture" for k in ["JwtOptions__SigningKey", "DatabaseOptions__ConnectionString",
                    "GITHUB_TOKEN", "OTEL_EXPORTER_OTLP_ENDPOINT", "DOTNET_STARTUP_HOOKS", "HTTP_PROXY"]}
        with patch.dict(os.environ, injected):
            env = compare.environment(Path.cwd())
        self.assertFalse(injected.keys() & env.keys())
        self.assertEqual(env["DOTNET_PROCESSOR_COUNT"], "2")
        self.assertEqual(env["HOME"], env["TMPDIR"])

    def test_shape_rejects_incomplete_or_incomparable_samples(self):
        compare.validate(fixture(), 256, 1000)
        for field, value in [("samples", 900), ("warmup", 0), ("processors", 4),
                             ("catalog_size", 0), ("bodies_sha256", "bad"), ("rows", [])]:
            data = fixture()
            data[field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                compare.validate(data, 256, 1000)

    def test_metric_rejects_drift_or_impossible_values(self):
        for field, value in [("batch", 3), ("operations", 0), ("p50_us", 0), ("p95_us", 2),
                             ("p99_us", float("nan")), ("ops_s", 42), ("elapsed_ticks", 0),
                             ("alloc_B_op", 1), ("allocated_bytes", -5), ("process_peak_B", 1),
                             ("collections", [0, 0, -1]), ("name", "unknown")]:
            data = fixture()
            data["rows"][0][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                compare.validate(data, 256, 1000)

    def test_fresh_trials_alternate_roles(self):
        subjects = {"baseline": "a", "candidate": "b"}
        with patch.object(compare, "trial", return_value=compare.validate(fixture(), 256, 1000)) as invoke:
            with contextlib.redirect_stdout(io.StringIO()) as output:
                history = compare.measure(subjects, 6, 256, 1000)
                compare.report(history)
        self.assertEqual([c.args[0] for c in invoke.call_args_list], list("abba" * 3))
        records = [json.loads(line) for line in output.getvalue().splitlines()]
        self.assertEqual(sum(r["kind"] == "trial" for r in records), 72)
        self.assertEqual(records[-1], {"kind": "complete", "pairs": 6, "workloads": 6, "metrics": 8})

    def test_body_or_runtime_drift_prevents_completion(self):
        for field, value in [("bodies_sha256", "B" * 64), ("arch", "Arm64"), ("server_gc", False)]:
            first = compare.validate(fixture(), 256, 1000)
            second = compare.validate(fixture(), 256, 1000)
            second[0][field] = value
            with patch.object(compare, "trial", side_effect=[first, second]):
                with contextlib.redirect_stdout(io.StringIO()) as output, self.assertRaises(ValueError):
                    compare.measure({"baseline": "a", "candidate": "b"}, 6, 256, 1000)
                self.assertNotIn("complete", output.getvalue())

    def test_driver_logs_are_not_echoed_on_failure(self):
        with patch.object(compare.subprocess, "run") as run:
            run.return_value.returncode = 1
            run.return_value.stderr = "Unhandled exception. System.ArgumentException: fixture-value"
            with self.assertRaises(RuntimeError) as caught:
                compare.trial(Path.cwd(), 10, 100)
            self.assertNotIn("fixture-value", str(caught.exception))


class PairedSignals(unittest.TestCase):
    def test_throughput_has_opposite_direction_from_latency(self):
        base, test = [100] * 6, [120] * 6
        self.assertEqual(compare.summarize_metric("p95_us", base, test)["signal"], "repeatable_regression")
        self.assertEqual(compare.summarize_metric("ops_s", base, test)["signal"], "repeatable_improvement")

    def test_pair_and_noise_guards(self):
        for data, expected in [([120] * 4, "insufficient_pairs"), ([103] * 6, "within_band"),
                               ([125, 95] * 3, "unresolved_noise_or_mixed"),
                               ([125] * 5 + [100], "unresolved_noise_or_mixed"),
                               ([120, 210] * 3, "unresolved_noise_or_mixed")]:
            with self.subTest(data=data):
                result = compare.summarize_metric("p50_us", [100] * len(data), data)
                self.assertEqual(result["signal"], expected)
        with self.assertRaises(ValueError):
            compare.summarize_metric("p50_us", [100] * 6, [120] * 5)

    def test_zero_baseline_allocation_and_memory(self):
        self.assertEqual(compare.summarize_metric("alloc_B_op", [0] * 6, [0] * 6)["signal"], "within_band")
        self.assertEqual(compare.summarize_metric("alloc_B_op", [0] * 6, [1] * 6)["signal"],
                         "unresolved_zero_baseline")
        self.assertEqual(compare.summarize_metric("alloc_B_op", [32] * 6, [40] * 6)["signal"], "within_band")
        self.assertEqual(compare.summarize_metric("alloc_B_op", [1000] * 6, [800] * 6)["signal"],
                         "repeatable_improvement")
        self.assertEqual(compare.summarize_metric("rss_end_B", [100] * 6, [130] * 6)["signal"],
                         "process_observation")


if __name__ == "__main__":
    unittest.main()
