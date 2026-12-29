"""Exercise the deployment preflight with no credentials, external endpoints or services."""
import json
from pathlib import Path
import re
import runpy
import shutil
import subprocess
import sys
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[2]
FOLDER = ROOT / "deploy/docker"
PUBLIC = ("API_URL", "ADMIN_URL", "DASHBOARD_URL", "S3_PUBLIC_URL")
BASE = (FOLDER / "docker-compose.yml").read_text(encoding="utf-8")
HTTPS = (FOLDER / "docker-compose.https.yml").read_text(encoding="utf-8")


def services(config):
    return dict(re.findall(r"^  ([\w-]+):\n((?:    [^\n]*\n)+)",
                           re.sub(r"(?m)^#.*\n", "", config), re.MULTILINE))


def portal_variant(test, root, frontend):
    docker = root / "deploy/docker"
    test.assertFalse((root / "tools/compatibility").exists())
    test.assertTrue((docker / "maintenance/check-environment.sh").is_file())
    for filename in ("docker-compose.yml", "docker-compose.https.yml"):
        data = (docker / filename).read_text(encoding="utf-8")
        test.assertNotIn("#if (frontend)", data)
        model = services(data)
        test.assertIn("api", model)
        for portal in ("admin", "dashboard"):
            test.assertEqual(portal in model, frontend)
        if filename == "docker-compose.yml":
            test.assertEqual('GHAYL_WEB_REQUIRED: "1"' in model["config-check"], frontend)
            test.assertIn("RealtimeOptions__UnprefixedChannel: ${GHAYL_REALTIME_CHANNEL:-ghayl-signalr}",
                          model["api"])
            test.assertEqual(data.count("CachingOptions__KeyPrefix: ${GHAYL_REDIS_KEY_PREFIX:-}"), 2)
        else:
            for name in ("GHAYL_ADMIN_DOMAIN", "GHAYL_DASHBOARD_DOMAIN"):
                test.assertEqual(name in model["caddy"], frontend)


class Settings(unittest.TestCase):
    def check(self, values, missing=None, frontend=True):
        env = {"GHAYL_WEB_REQUIRED": "1"} if frontend else {}
        shell = shutil.which("sh")
        if shell is None and sys.platform == "win32":
            shell = shutil.which("sh.exe", path="C:/Program Files/Git/bin")
        self.assertIsNotNone(shell)
        p = subprocess.run([shell, "maintenance/check-environment.sh"], cwd=FOLDER,
                           env={**env, **values}, capture_output=True, timeout=10)
        self.assertEqual(p.returncode, 0 if missing is None else 1)
        self.assertEqual(p.stdout, b"")
        if missing is None:
            self.assertEqual(p.stderr, b"")
        else:
            self.assertIn(missing.encode(), p.stderr)
            self.assertNotIn(b".invalid", p.stderr)
            self.assertNotIn(b"sentinel", p.stderr)

    def setUp(self):
        self.current = {"GHAYL_" + s: "https://" + str(i) + ".invalid" for i, s in enumerate(PUBLIC)}

    def test_only_the_selected_origins_satisfy_preflight(self):
        self.check(self.current)
        self.check(self.current, frontend=False)
        for key in self.current:
            with self.subTest(key=key):
                rest = dict(self.current)
                value = rest.pop(key)
                self.check(rest, key)
                self.check({**rest, "OTHER_" + key: value}, key)
                self.check({**rest, key: ""}, key)
                self.check({**rest, key: " \t "}, key)
                self.check({**rest, key: "https://sentinel.invalid bad"}, key)
                self.check(rest, None if key == "GHAYL_API_URL" else key, frontend=False)
        self.check({**self.current, "GHAYL_WEB_REQUIRED": "sentinel"}, "GHAYL_WEB_REQUIRED")

    def test_public_check_receives_only_public_inputs_before_data_services(self):
        model = services(BASE)
        job = model["config-check"]
        self.assertIn("network_mode: none", job)
        self.assertIn("read_only: true", job)
        self.assertIn('GHAYL_WEB_REQUIRED: "1"', job)
        names = re.findall(r"^      ([A-Za-z_]\w*):", job, re.MULTILINE)
        self.assertCountEqual(names, [*self.current, "GHAYL_WEB_REQUIRED"])
        for key in self.current:
            self.assertRegex(job, rf"{key}: &[a-z-]+ \$\{{{key}:-\}}")
        for name in ("postgres", "redis", "rustfs", "mailpit"):
            self.assertIn("config-check: { condition: service_completed_successfully }", model[name])

    def test_input_inventory_and_required_secrets(self):
        sample = (FOLDER / ".env.example").read_text(encoding="utf-8")
        inputs = set(re.findall(r"^(?:# )?([A-Z][A-Z0-9_]*)=", sample, re.MULTILINE))
        self.assertTrue(set(self.current) <= inputs)
        self.assertIn("GHAYL_REALTIME_CHANNEL=ghayl-signalr", sample)
        self.assertNotRegex(BASE + HTTPS, r"\$\{[^}]*\$\{")
        references = set(re.findall(r"(?<!\$)\$\{([A-Z][A-Z0-9_]*)", BASE + HTTPS))
        self.assertEqual(references - {"COMPOSE_PROJECT_NAME"}, inputs - {"COMPOSE_PROFILES"})
        required = {"POSTGRES_PASSWORD", "REDIS_PASSWORD", "RUSTFS_ACCESS_KEY", "RUSTFS_SECRET_KEY",
                    "JWT_SIGNING_KEY", "SEED_ADMIN_PASSWORD", "HANGFIRE_USERNAME", "HANGFIRE_PASSWORD"}
        self.assertEqual(set(re.findall(r"\$\{(\w+):\?", BASE)), required)
        self.assertEqual(set(re.findall(r"\$\{(\w+):\?", HTTPS)),
                         {"GHAYL_ACME_EMAIL", "GHAYL_API_DOMAIN", "GHAYL_ADMIN_DOMAIN",
                          "GHAYL_DASHBOARD_DOMAIN", "GHAYL_S3_DOMAIN"})

    def test_loopback_ports_and_mail_defaults(self):
        model = services(BASE)
        ports = (
            ("api", "API", 8080, 8080), ("admin", "ADMIN", 8081, 80),
            ("dashboard", "DASHBOARD", 8082, 80), ("rustfs", "S3", 9000, 9000),
            ("mailpit", "MAILPIT", 8025, 8025),
        )
        for service, key, external, internal in ports:
            self.assertIn(f'"127.0.0.1:${{GHAYL_{key}_PORT:-{external}}}:{internal}"', model[service])
        for option, key, fallback in (
            ("Host", "HOST", "mailpit"), ("Port", "PORT", "1025"), ("Security", "SECURITY", "None"),
            ("UserName", "USERNAME", ""), ("Password", "PASSWORD", ""),
        ):
            self.assertIn(f"MailOptions__Smtp__{option}: ${{GHAYL_SMTP_{key}:-{fallback}}}", model["api"])
        self.assertIn("MailOptions__From: ${GHAYL_MAIL_FROM:-no-reply@ghaylstack.local}", model["api"])

    def test_backplane_and_key_namespace_are_independent(self):
        model = services(BASE)
        for name in ("api", "migrator"):
            self.assertIn("CachingOptions__KeyPrefix: ${GHAYL_REDIS_KEY_PREFIX:-}", model[name])
        setting = "RealtimeOptions__UnprefixedChannel: ${GHAYL_REALTIME_CHANNEL:-ghayl-signalr}"
        self.assertIn(setting, model["api"])
        self.assertEqual(BASE.count("GHAYL_REALTIME_CHANNEL"), 1)
        self.assertNotIn("RealtimeOptions", model["migrator"])

    def test_origin_bindings_and_inactivity_overrides(self):
        model = services(BASE)
        api = model["api"]
        for index, origin in enumerate(("admin", "dashboard")):
            for family in ("FrontendOptions", "CorsOptions"):
                self.assertIn(f"{family}__AllowedOrigins__{index}: *{origin}-origin", api)
        self.assertIn("FrontendOptions__DefaultOrigin: *dashboard-origin", api)
        self.assertIn("Files__PublicDelivery__Origin: *api-origin", api)
        self.assertIn("Storage__S3__PresignServiceUrl: *presign-origin", api)
        self.assertIn('Storage__S3__PublicRead: "false"', api)
        self.assertIn("RUSTFS_CORS_ALLOWED_ORIGINS: ${GHAYL_ADMIN_URL:-},${GHAYL_DASHBOARD_URL:-}",
                      model["rustfs"])
        for name in ("admin", "dashboard"):
            self.assertIn("GHAYL_API_URL: *api-origin", model[name])
            self.assertIn("GHAYL_DEFAULT_TENANT: ${GHAYL_DEFAULT_TENANT:-root}", model[name])
            self.assertIn("GHAYL_DEFAULT_LANGUAGE: ${GHAYL_DEFAULT_LANGUAGE:-}", model[name])
            self.assertIn(f"GHAYL_INACTIVITY_IDLE_MS: ${{GHAYL_{name.upper()}_INACTIVITY_IDLE_MS:-}}",
                          model[name])
            self.assertIn("GHAYL_INACTIVITY_WARNING_MS: ${GHAYL_INACTIVITY_WARNING_MS:-}", model[name])
        self.assertIn("GHAYL_DASHBOARD_URL: *dashboard-origin", model["admin"])
        self.assertNotIn("GHAYL_DASHBOARD_URL", model["dashboard"])

    def test_historical_tools_stay_outside_distribution(self):
        template = json.loads((ROOT / ".template.config/template.json").read_bytes())
        self.assertIn("tools/compatibility/**", template["sources"][0]["exclude"])
        self.assertIn("tools/compatibility/", (ROOT / ".dockerignore").read_text().splitlines())
        self.assertNotIn("tools/compatibility/", (ROOT / "templates/content-files.txt").read_text("utf-8"))
        # Exercise the generator against a synthetic Git index without writing a manifest.
        index = b"tools/compatibility/sample/convert.py\0deploy/docker/.env.example\0"
        with (patch("subprocess.check_output", return_value=index),
              patch.object(Path, "read_text", return_value="deploy/docker/.env.example\n"),
              patch.object(Path, "write_text", side_effect=AssertionError),
              patch.object(sys, "argv", ["manifest.py", "--check"])):
            runpy.run_path(str(ROOT / "templates/manifest.py"))

    def test_proxy_address_is_reserved_first(self):
        model = services(HTTPS)
        for upstream in ("admin", "dashboard", "rustfs", "api"):
            self.assertIn("caddy: { condition: service_started }", model[upstream])
        self.assertIn("config-check: { condition: service_completed_successfully }", model["caddy"])
        self.assertIn("GHAYL_PROXY_IP", model["api"])
        self.assertIn("GHAYL_PROXY_IP", model["caddy"])


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] in ("--generated-web", "--generated-api"):
        portal_variant(unittest.TestCase(), Path(sys.argv[2]), sys.argv[1] == "--generated-web")
    else:
        unittest.main()
