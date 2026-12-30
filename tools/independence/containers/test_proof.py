"""Independent, offline checks for the proof driver. No engine, network or credentials."""

import contextlib
import io
import json
import os
import subprocess
import sys
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

import probes
import proof


ROOT = Path(__file__).resolve().parent
PROJECT = "proof" + "a" * 24


def sample():
    env = proof.fresh_env(ROOT, PROJECT)
    model = {
        "name": PROJECT,
        "networks": {k: {"name": f"{PROJECT}_{k}", "internal": True} for k in ("default", "edge")},
        "volumes": {k: {"name": f"{PROJECT}_{k}"} for k in proof.VOLUMES},
        "services": {},
    }
    for name in proof.SERVICES:
        service = {
            "build": {"context": str(ROOT), "dockerfile": "proof.py"},
            "image": f"{PROJECT}-{name}",
            "networks": {"default": None},
        }
        model["services"][name] = service
    services = model["services"]
    services["config-check"].pop("networks")
    services["config-check"]["network_mode"] = "none"
    services["config-check"]["environment"] = {
        "GHAYL_WEB_REQUIRED": "1",
        **{key: env[key] for key in proof.PUBLIC_URLS},
    }
    for portal, idle in (("admin", "420000"), ("dashboard", "660000")):
        services[portal]["environment"] = {
            "GHAYL_API_URL": "https://api.localhost",
            "GHAYL_DEFAULT_TENANT": "root",
            "GHAYL_DEFAULT_LANGUAGE": "ar",
            "GHAYL_INACTIVITY_IDLE_MS": idle,
            "GHAYL_INACTIVITY_WARNING_MS": "45000",
        }
    services["admin"]["environment"]["GHAYL_DASHBOARD_URL"] = env["GHAYL_DASHBOARD_URL"]
    services["migrator"]["command"] = ["apply", "--seed"]
    for name in ("migrator", "api"):
        services[name]["environment"] = {
            "DOTNET_ENVIRONMENT": "Production",
            "DatabaseOptions__ConnectionString": "Host=postgres;Database=ghaylstack-db;Username=ghaylstack;Password="
            + env["POSTGRES_PASSWORD"]
            + ";GSS Encryption Mode=Disable",
            "CachingOptions__Redis": "redis,password=" + env["REDIS_PASSWORD"],
            "CachingOptions__KeyPrefix": PROJECT,
            "Seed__DefaultAdminPassword": env["SEED_ADMIN_PASSWORD"],
        }
    services["api"]["environment"].update(
        {
            "RealtimeOptions__UnprefixedChannel": "ghayl-signalr",
            "Files__PublicDelivery__Origin": env["GHAYL_API_URL"],
            "Storage__S3__PresignServiceUrl": env["GHAYL_S3_PUBLIC_URL"],
            "CorsOptions__AllowedOrigins__0": env["GHAYL_ADMIN_URL"],
            "CorsOptions__AllowedOrigins__1": env["GHAYL_DASHBOARD_URL"],
            "FrontendOptions__AllowedOrigins__0": env["GHAYL_ADMIN_URL"],
            "FrontendOptions__AllowedOrigins__1": env["GHAYL_DASHBOARD_URL"],
            "FrontendOptions__DefaultOrigin": env["GHAYL_DASHBOARD_URL"],
            "Storage__S3__ServiceUrl": "http://rustfs:9000",
            "MailOptions__Smtp__Host": "mailpit",
            "AllowedHosts": "api.localhost",
            "TrustedProxyOptions__KnownProxies__0": "172.30.241.2",
        }
    )
    return model, env


class Safeguards(unittest.TestCase):
    def test_push_event_and_pins(self):
        env = {
            "GITHUB_ACTIONS": "true",
            "GITHUB_SERVER_URL": "https://github.com",
            "RUNNER_ENVIRONMENT": "github-hosted",
            "RUNNER_OS": "Linux",
            "GITHUB_EVENT_NAME": "push",
            "GITHUB_REF": "refs/heads/codex/qa-container-proof",
            "GITHUB_REPOSITORY": "GhaylStack/ghaylstack",
            "GITHUB_SHA": "b" * 40,
            "CANDIDATE_SHA": "c" * 40,
        }
        event = {
            "repository": {"full_name": env["GITHUB_REPOSITORY"], "visibility": "public", "private": False},
            "deleted": False,
            "ref": env["GITHUB_REF"],
            "after": env["GITHUB_SHA"],
        }
        proof.verify_event(env, event)
        for key, value in (
            ("GITHUB_REF", "refs/heads/main"),
            ("GITHUB_EVENT_NAME", "pull_request"),
            ("GITHUB_REPOSITORY", "other/ghaylstack"),
            ("CANDIDATE_SHA", "main"),
            ("GITHUB_SHA", "0" * 40),
            ("RUNNER_ENVIRONMENT", "self-hosted"),
        ):
            with self.subTest(key=key), self.assertRaises(ValueError):
                proof.verify_event({**env, key: value}, event)
        for overrides in (
            {"deleted": True},
            {"after": "a" * 40},
            {"repository": {**event["repository"], "private": True}},
            {"repository": {**event["repository"], "visibility": "internal"}},
        ):
            with self.assertRaises(ValueError):
                proof.verify_event(env, {**event, **overrides})

    def test_env_clean_and_per_run(self):
        with patch.dict(
            os.environ,
            {
                "DOCKER_HOST": "remote",
                "GITHUB_TOKEN": "sentinel",
                "SEED_ADMIN_PASSWORD": "sentinel",
                "COMPOSE_FILE": "/other",
            },
        ):
            first, second = (proof.fresh_env(ROOT, PROJECT) for _ in range(2))
        self.assertFalse({"DOCKER_HOST", "GITHUB_TOKEN", "COMPOSE_FILE"} & first.keys())
        self.assertNotIn("sentinel", first.values())
        for key in (
            "JWT_SIGNING_KEY",
            "SEED_ADMIN_PASSWORD",
            "POSTGRES_PASSWORD",
            "REDIS_PASSWORD",
            "RUSTFS_ACCESS_KEY",
            "RUSTFS_SECRET_KEY",
            "HANGFIRE_PASSWORD",
        ):
            self.assertNotEqual(first[key], second[key])
        self.assertTrue(all(x.endswith(".localhost") for x in probes.HOSTS.values()))

    def test_no_external_state_or_exposure(self):
        model, env = sample()
        proof.validate_model(model, ROOT, env)
        for key, value in (
            ("name", "shared"),
            ("volumes.pg18_alpine_data.external", True),
            ("volumes.redis_data.name", "real-data"),
            ("networks.edge.internal", False),
            ("networks.default.driver", "host"),
            ("services.api.ports", [443]),
            ("services.api.network_mode", "host"),
            ("services.api.privileged", True),
            ("services.admin.build.context", str(ROOT.parent)),
            ("services.admin.build.ssh", ["default"]),
            ("services.caddy.image", "registry/tag"),
            ("services.caddy.volumes", [{"type": "bind", "source": str(ROOT), "read_only": True}]),
            ("services.migrator.command", ["seed-demo"]),
            ("services.migrator.environment.DatabaseOptions__ConnectionString", "Host=remote"),
            ("services.api.environment.CachingOptions__Redis", "remote"),
            ("services.api.environment.CachingOptions__KeyPrefix", ""),
            ("services.migrator.environment.CachingOptions__KeyPrefix", "different"),
            ("services.api.environment.RealtimeOptions__UnprefixedChannel", "different"),
            ("services.api.environment.Files__PublicDelivery__Origin", "https://remote.invalid"),
            ("services.api.environment.Storage__S3__PresignServiceUrl", "https://remote.invalid"),
            ("services.api.environment.CorsOptions__AllowedOrigins__0", "*"),
            ("services.api.environment.FrontendOptions__DefaultOrigin", "https://remote.invalid"),
            ("services.config-check.environment.GHAYL_SMTP_PASSWORD", "sentinel"),
            ("services.config-check.environment.GHAYL_WEB_REQUIRED", "0"),
            ("services.admin.environment.GHAYL_INACTIVITY_IDLE_MS", "660000"),
            ("services.dashboard.environment.GHAYL_DEFAULT_LANGUAGE", "en-US"),
            ("services.dashboard.environment.GHAYL_SMTP_PASSWORD", "sentinel"),
            ("services.api.environment.MailOptions__Smtp__Host", "remote"),
            ("services.api.environment.Storage__S3__ServiceUrl", "https://remote.invalid"),
        ):
            model, env = sample()
            *parts, last = key.split(".")
            node = model
            for part in parts:
                node = node[part]
            node[last] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                proof.validate_model(model, ROOT, env)

    def test_configuration_failure_stops_before_engine_or_retry(self):
        job = object.__new__(proof.Deployment)
        job.compose = ["compose", "-p", PROJECT]
        job.env = proof.fresh_env(ROOT, PROJECT)
        original = dict(job.env)
        error = subprocess.CalledProcessError(1, "sentinel", stderr=b"GHAYL_API_URL required sentinel")
        job.docker = Mock(side_effect=error)
        with self.assertRaises(subprocess.CalledProcessError):
            job.build()
        job.docker.assert_called_once_with(*job.compose, "config", "--format", "json")
        self.assertEqual(job.env, original)
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            proof.failure(job.phase, error)
        self.assertEqual(json.loads(out.getvalue())["public_url_keys"], ["GHAYL_API_URL"])
        self.assertNotIn("sentinel", out.getvalue())

    def test_portal_settings_reach_the_rendered_config(self):
        shell = (200, {"content-type": "text/html"}, b'<script src="/assets/app.js"></script>')
        bundle = (200, {"content-type": "application/javascript"}, b"x" * 101)
        for name, idle in (("admin", 420000), ("dashboard", 660000)):
            config = {
                "apiBase": "https://" + probes.HOSTS["api"], "defaultTenant": "root",
                "defaultLanguage": "ar", "inactivityWarningMs": 45000, "inactivityIdleMs": idle,
            }
            if name == "admin":
                config["dashboardUrl"] = "https://" + probes.HOSTS["dashboard"]

            def render(settings):
                return Mock(side_effect=[shell, bundle, (200, {}, json.dumps(settings).encode())])

            probes.frontend(render(config), name)
            for key, value in (("defaultLanguage", "en-US"), ("inactivityWarningMs", 0),
                               ("inactivityIdleMs", str(idle))):
                with self.assertRaises(ValueError):
                    probes.frontend(render({**config, key: value}), name)

    def test_deny_collision_before_cleanup(self):
        job = object.__new__(proof.Deployment)
        job.project = PROJECT
        job.build = Mock()
        job.docker = Mock(return_value=b"existing\n")
        with self.assertRaises(ValueError):
            job.run()
        self.assertEqual(job.docker.call_count, 1)
        self.assertNotIn("down", job.docker.call_args.args)

    def test_own_cleanup_on_failed_startup(self):
        job = object.__new__(proof.Deployment)
        job.compose = ["compose", "-p", PROJECT]
        job.phase = "startup"
        job.build, job.ensure_unused = Mock(), Mock()
        job.deploy = Mock(side_effect=ValueError())
        job.docker = Mock()
        with self.assertRaises(ValueError), contextlib.redirect_stdout(io.StringIO()):
            job.run()
        args = job.docker.call_args.args
        self.assertEqual(args[:5], ("compose", "-p", PROJECT, "down", "--volumes"))
        self.assertNotIn("--remove-orphans", args)
        self.assertEqual(job.ensure_unused.call_count, 2)

    def test_error_output_never_relayed(self):
        failure = subprocess.CalledProcessError(7, "sentinel", output=b"sentinel", stderr=b"sentinel")
        out = io.StringIO()
        with (
            patch.object(proof, "verify_checkouts", side_effect=failure),
            contextlib.redirect_stdout(out),
            contextlib.redirect_stderr(out),
        ):
            self.assertEqual(proof.main(), 1)
        self.assertEqual(
            json.loads(out.getvalue()), {"step": "source", "ok": False, "timeout": False, "exit": 7}
        )

    def test_redacted_build_categories(self):
        error = subprocess.CalledProcessError(1, "private", stderr=b"npm error private")
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            proof.failure("build-admin", error)
        self.assertEqual(
            json.loads(out.getvalue()),
            {
                "step": "build-admin",
                "ok": False,
                "timeout": False,
                "exit": 1,
                "category": "npm",
            },
        )

    def test_runtime_evidence_must_be_complete(self):
        job = object.__new__(proof.Deployment)
        job.project, job.compose = PROJECT, ["compose"]
        job.images = {name: "local-" + name for name in proof.SERVICES}
        records = {}
        for i, name in enumerate(sorted(proof.SERVICES)):
            records[name] = {
                "Config": {
                    "Labels": {"com.docker.compose.service": name, "com.docker.compose.project": PROJECT},
                    "User": "101",
                },
                "Image": job.images[name],
                "RestartCount": 0,
                "Id": f"{i:064x}",
                "HostConfig": {"Privileged": False, "PortBindings": {}},
                "NetworkSettings": {"Networks": {PROJECT + "_default": {}}},
                "State": {
                    "Status": "exited" if name in proof.JOBS else "running",
                    "Health": {"Status": "healthy"},
                    "ExitCode": 0,
                },
            }

        def inspect(*args):
            if args[0] == "compose":
                return "\n".join(x["Id"] for x in records.values()).encode()
            return json.dumps(list(records.values())).encode()

        job.docker = inspect
        self.assertEqual(set(job.containers()), proof.SERVICES)
        for record, key, value in (
            (records["api"], "Image", "stale"),
            (records["api"], "RestartCount", 1),
            (records["api"]["Config"], "User", "root"),
            (records["admin"]["HostConfig"], "PortBindings", {"80/tcp": [{}]}),
            (records["migrator"]["State"], "ExitCode", 1),
            (records["postgres"]["State"]["Health"], "Status", "unhealthy"),
            (records["rustfs-init"]["State"], "Status", "running"),
            (records["dashboard"]["NetworkSettings"], "Networks", {"public": {}}),
        ):
            with self.subTest(key=key), patch.dict(record, {key: value}), self.assertRaises(ValueError):
                job.containers()
        with patch.dict(records["mailpit"]["State"]["Health"], {"Status": "starting"}):
            self.assertIsNone(job.containers(startup=True))
            with self.assertRaises(ValueError):
                job.containers()
        del records["migrator"]
        with self.assertRaises(ValueError):
            job.containers()

    def test_local_tls_and_no_secrets_on_cli(self):
        run = Mock(return_value=b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n\r\n{}")
        for path, params, sentinel in (
            (probes.PROFILE, {"token": "header.sentinel.signature"}, "sentinel"),
            (probes.TOKEN, {"method": "POST", "data": b"sentinel"}, "sentinel"),
        ):
            probes.request(run, "edge", "api", path, **params)
            args = run.call_args.args
            self.assertIn("api.localhost:443:127.0.0.1", args)
            self.assertIn(probes.CA, args)
            self.assertFalse({"--insecure", "-k", "--location", "-L"} & set(args))
            self.assertNotIn(sentinel, " ".join(args))
            self.assertIn(sentinel.encode(), run.call_args.kwargs["data"])
        for path in ("//remote.invalid", "/../other", "https://remote.invalid"):
            with self.assertRaises(ValueError):
                probes.request(run, "edge", "api", path)
        with self.assertRaises(ValueError):
            probes.request(run, "edge", "api", probes.PROFILE, token="header.\n.bad")
        self.assertEqual(run.call_count, 2)

    def test_profile_requires_denial_then_verified_identity(self):
        denied = (401, {}, b"")
        token = (200, {}, b'{"accessToken":"a.b.c"}')
        user = (200, {}, b'{"email":"admin@root.com"}')
        endpoint = Mock(side_effect=[denied, token, user])
        probes.auth(endpoint, "synthetic")
        self.assertEqual([call.args for call in endpoint.call_args_list], [
            ("api", "/api/v1/identity/profile"),
            ("api", "/api/v1/identity/token/issue"),
            ("api", "/api/v1/identity/profile"),
        ])
        self.assertEqual(endpoint.call_args_list[1].kwargs["method"], "POST")
        self.assertEqual(endpoint.call_args_list[2].kwargs["token"], "a.b.c")
        for responses in ([user], [denied, denied], [denied, token, (200, {}, b'{"email":"other"}')]):
            with self.assertRaises(ValueError):
                probes.auth(Mock(side_effect=responses), "synthetic")

    def test_fallback_html_does_not_count_as_a_bundle(self):
        shell = (200, {"content-type": "text/html"}, b'<script src="/assets/app.js"></script>')
        with self.assertRaises(ValueError):
            probes.frontend(Mock(side_effect=[shell, shell]), "dashboard")

    def test_wildcard_origin_is_rejected(self):
        with self.assertRaises(ValueError):
            probes.origins(Mock(return_value=(204, {"access-control-allow-origin": "*"}, b"")))


if __name__ == "__main__":
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(Safeguards)
    result = unittest.TextTestRunner(stream=io.StringIO()).run(suite)
    ok = result.wasSuccessful() and result.testsRun > 0 and not result.skipped
    proof.emit("offline-tests", ok, tests=result.testsRun)
    sys.exit(0 if ok else 1)
