"""Exercise the deployment preflight with no credentials, external endpoints or services."""
import os
from pathlib import Path
import re
import shutil
import subprocess
import unittest


ROOT = Path(__file__).resolve().parents[2]
FOLDER = ROOT / "deploy/docker"
PREFLIGHT = FOLDER / "maintenance/check-environment.sh"
PUBLIC = ("API_URL", "ADMIN_URL", "DASHBOARD_URL", "S3_PUBLIC_URL")


def previous(key):
    config = PREFLIGHT.read_text(encoding="utf-8")
    name, = re.findall(r'^check_alias ' + key + r' "\$\{GHAYL_' + key
                      + r':-\}" "\$\{([A-Z]+_' + key + r'):-\}"$', config, re.MULTILINE)
    return name


class Settings(unittest.TestCase):
    def check(self, values, ok, frontend=True):
        env = {key: os.environ[key] for key in ("PATH", "SYSTEMROOT", "WINDIR") if key in os.environ}
        if frontend:
            env["GHAYL_WEB_REQUIRED"] = "1"
        shell = shutil.which("sh")
        self.assertIsNotNone(shell)
        p = subprocess.run([shell, "maintenance/check-environment.sh"], cwd=FOLDER,
                           env={**env, **values}, capture_output=True, timeout=10)
        self.assertEqual(p.returncode, 0 if ok else 1)
        self.assertEqual(p.stdout, b"")
        self.assertNotIn(b".invalid", p.stderr)
        if ok:
            self.assertEqual(p.stderr, b"")
        else:
            self.assertIn(b"GHAYL_", p.stderr)

    def setUp(self):
        self.current = {"GHAYL_" + s: "https://" + str(i) + ".invalid" for i, s in enumerate(PUBLIC)}
        self.former = {previous(s): self.current["GHAYL_" + s] for s in PUBLIC}

    def test_either_namespace_or_equal_values(self):
        self.check(self.current, True)
        self.check(self.former, True)
        self.check({**self.current, **self.former}, True)

    def test_conflicting_values_are_rejected_before_migration(self):
        for suffix in PUBLIC:
            with self.subTest(key=suffix):
                self.check({**self.current, previous(suffix): "https://different.invalid"}, False)

    def test_missing_or_empty_settings(self):
        for suffix in PUBLIC:
            with self.subTest(key=suffix):
                rest = dict(self.current)
                del rest["GHAYL_" + suffix]
                self.check(rest, False)
                self.check({**rest, previous(suffix): "", "GHAYL_" + suffix: ""}, False)
                self.check(rest, suffix == "API_URL", frontend=False)

    def test_no_eager_requirement_inside_a_default(self):
        config = (FOLDER / "docker-compose.yml").read_text(encoding="utf-8")
        self.assertNotRegex(config, r"\$\{[^}]+:-\$\{[^}]+:\?")
        self.assertIn('GHAYL_WEB_REQUIRED: "1"', config)

    def test_proxy_address_is_reserved_first(self):
        config = (FOLDER / "docker-compose.https.yml").read_text(encoding="utf-8")
        config = re.sub(r"(?m)^#.*\n", "", config)
        services = dict(re.findall(r"^  ([\w-]+):\n((?:    [^\n]*\n)+)", config, re.MULTILINE))
        for upstream in ("admin", "dashboard", "rustfs", "api"):
            self.assertIn("caddy: { condition: service_started }", services[upstream])
        self.assertIn("config-check: { condition: service_completed_successfully }", services["caddy"])
        self.assertIn("GHAYL_PROXY_IP", services["api"])
        self.assertIn("GHAYL_PROXY_IP", services["caddy"])


if __name__ == "__main__":
    unittest.main()
