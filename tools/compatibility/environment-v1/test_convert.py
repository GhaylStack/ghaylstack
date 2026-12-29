"""Synthetic, offline checks. The test directory holds no operator files."""

import codecs
import contextlib
import io
import os
from pathlib import Path
import stat
import tempfile
import unittest
from unittest.mock import patch

import convert


ROOT = Path(__file__).resolve().parent
SAMPLE = b"FSH_API_URL=https://api.example.invalid\n"
PORTAL = b"""{
  "apiBase": "${FSH_API_URL}",
  "defaultTenant": "$GHAYL_DEFAULT_TENANT",
  "defaultLanguage": "$FSH_DEFAULT_LANGUAGE",
  "inactivityIdleMs": ${FSH_INACTIVITY_IDLE_MS},
  "inactivityWarningMs": $FSH_INACTIVITY_WARNING_MS,
  "regional": {"enabled":true},
  "brandingAssetOrigins": ["https://example.invalid"]
}"""


class Conversion(unittest.TestCase):
    def test_complete_inventory(self):
        values = {
            "ADMIN_URL": "https://admin.example.invalid",
            "API_URL": "https://api.example.invalid",
            "DASHBOARD_URL": "https://app.example.invalid",
            "S3_PUBLIC_URL": "https://s3.example.invalid",
            "ADMIN_PORT": "8081", "API_PORT": "8080", "DASHBOARD_PORT": "8082", "S3_PORT": "9000",
            "MAILPIT_PORT": "8025", "MAIL_FROM": "mail@example.invalid",
            "SMTP_HOST": "mailpit", "SMTP_PORT": "1025", "SMTP_SECURITY": "None",
            "SMTP_USERNAME": "", "SMTP_PASSWORD": "'synthetic $literal # spaces = text'",
            "DEFAULT_LANGUAGE": "ar", "DEFAULT_TENANT": "root",
            "ADMIN_INACTIVITY_IDLE_MS": "600000", "DASHBOARD_INACTIVITY_IDLE_MS": "1200000",
            "INACTIVITY_WARNING_MS": "60000", "REDIS_KEY_PREFIX": "untouched:prod:",
        }
        self.assertEqual(convert.COMPOSE, set(values))

        def render(prefix):
            return "".join(prefix + key + "=" + value + "\n" for key, value in values.items()).encode()

        original, target = render("FSH_"), render("GHAYL_")
        self.assertEqual(convert.convert(original, "compose"), target)
        self.assertEqual(convert.convert(target, "compose"), target)
        for key in convert.REQUIRED["compose"]:
            partial = original.replace(f"FSH_{key}={values[key]}\n".encode(), b"")
            with self.subTest(key=key):
                with self.assertRaises(convert.Rejected):
                    convert.convert(partial, "compose")
                if key == "API_URL":
                    self.assertEqual(convert.convert(partial, "api-only"),
                                     target.replace(f"GHAYL_{key}={values[key]}\n".encode(), b""))
                else:
                    with self.assertRaises(convert.Rejected):
                        convert.convert(partial, "api-only")

    def test_exact_bytes_and_mixed_keys(self):
        header = codecs.BOM_UTF8 + "# تعليقات FSH_API_URL\r\n\n".encode()
        tail = (b'GHAYL_DEFAULT_LANGUAGE="en-GB" # channel\r\n'
                b"UNRELATED='FSH_DEFAULT_LANGUAGE=$FSH_KEY'\r\n"
                b"   FSH_INACTIVITY_IDLE_MS = 123  # intact\t")
        data = header + SAMPLE + tail
        self.assertEqual(convert.convert(data, "dashboard"),
                         header + SAMPLE.replace(b"FSH_", b"GHAYL_")
                         + tail.replace(b"FSH_INACTIVITY_IDLE_MS", b"GHAYL_INACTIVITY_IDLE_MS"))

    def test_direct_profile_contracts(self):
        self.assertEqual(convert.convert(SAMPLE, "dashboard"), SAMPLE.replace(b"FSH_", b"GHAYL_"))
        with self.assertRaises(convert.Rejected):
            convert.convert(SAMPLE, "admin")
        line = b"FSH_DASHBOARD_URL=https://app.example.invalid\n"
        self.assertEqual(convert.convert(SAMPLE + line, "admin"), (SAMPLE + line).replace(b"FSH_", b"GHAYL_"))
        with self.assertRaises(convert.Rejected):
            convert.convert(SAMPLE + line, "dashboard")
        for tag in (b"en-US", b"ar", b"AR-OM", b"en-GB", b"Ar", b"en"):
            self.assertIn(tag, convert.convert(SAMPLE + b"FSH_DEFAULT_LANGUAGE='" + tag + b"'", "dashboard"))

    def test_invalid_input_is_refused(self):
        for extra in (
            b"FSH_DEFAULT_LANGUAGE=", b"FSH_DEFAULT_LANGUAGE=''", b"GHAYL_DEFAULT_LANGUAGE=fr",
            b"FSH_DEFAULT_LANGUAGE=en--US", b"FSH_DEFAULT_LANGUAGE=en/GB",
            b"FSH_DEFAULT_LANGUAGE=${LOCALE:-ar}", b"FSH_DEFAULT_LANGUAGE='$LANG'",
            b"FSH_DEFAULT_LANGUAGE=ar\nGHAYL_DEFAULT_LANGUAGE=en-US", b"FSH_UNKNOWN=x",
            b"FSH_API_URL=https://api.example.invalid", b"GHAYL_API_URL=https://api.example.invalid",
            b"GHAYL_API_URL=", b"GHAYL_API_URL=https://other.invalid", b"ABC=1\nabc=2",
            b"fsh_API_URL=1", b"ghayl_DEFAULT_TENANT=other", b"FSH_INACTIVITY_IDLE_MS=0005",
            b"FSH_DEFAULT_TENANT='x\"x'", b"X=one two", b"X='unfinished", b"X='one'\t'other'",
            b"X='x\ny'", b"X=abc\\\nY=x", b"X=\x60command\x60", b"X=$(side_effect)",
            b"X=$PARAMETER", b'X="${FSH_API_URL}"', b"run something", b"export X=one",
            b"X:box", b"X", b"X=bad;test", b"X=ok\rY=bad", b"\xef\xbb\xbf", b"X=\xff",
            b"#\0", b"#x\xe2\x80\xa8Y=1", b"X=1#" + b"\t" * 1000,
            b"X=" + b" " * 50000 + b"$EXPANSION",
        ):
            with self.subTest(extra=extra), self.assertRaises((convert.Rejected, ValueError)):
                convert.convert(SAMPLE + extra, "dashboard")
        for value in (b"", b" ", b"no-scheme", b"https://user@api.invalid",
                      b"https://api.invalid/path", b"https://api.invalid:65536"):
            with self.assertRaises(convert.Rejected):
                convert.convert(b"FSH_API_URL=" + value, "dashboard")
        with self.assertRaises(convert.Rejected):
            convert.convert(b"#" * (convert.MAX_BYTES + 1), "dashboard")

    def test_mounted_templates(self):
        for name in ("dashboard", "admin"):
            raw = PORTAL
            if name == "admin":
                raw = raw[:-1] + b', "dashboardUrl": "${FSH_DASHBOARD_URL}"}'
            self.assertEqual(convert.convert(raw, name + "-template"), raw.replace(b"FSH_", b"GHAYL_"))
        for bad in (
            PORTAL.replace(b"$FSH_DEFAULT_LANGUAGE", b"ar"),
            PORTAL.replace(b"$FSH_DEFAULT_LANGUAGE", b"${FSH_DEFAULT_LANGUAGE:-ar}"),
            PORTAL.replace(b"$FSH_DEFAULT_LANGUAGE", b"$FSH_OTHER"),
            PORTAL.replace(b"$FSH_DEFAULT_LANGUAGE", b"$FSH_DEFAULT_LANGUAGE$GHAYL_DEFAULT_LANGUAGE"),
            PORTAL.replace(b"${FSH_API_URL}", b"$FSH_DEFAULT_TENANT"),
            PORTAL.replace(b"defaultLanguage", b"defaultTenant"),
            PORTAL.replace(b"${FSH_INACTIVITY_IDLE_MS}", b'"${FSH_INACTIVITY_IDLE_MS}"'),
            PORTAL.replace(b"FSH_INACTIVITY_IDLE_MS", b"FSH_INACTIVITY_WARNING_MS"),
            PORTAL.replace(b"true", b'"$FOREIGN"'), PORTAL.replace(b"true", b"NaN"),
            PORTAL.replace(b"true", b'true,"enabled":false'), PORTAL[:-1],
        ):
            with self.assertRaises((convert.Rejected, ValueError)):
                convert.convert(bad, "dashboard-template")
        with self.assertRaises(convert.Rejected):
            convert.convert(PORTAL, "admin-template")


class Files(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(dir=ROOT)
        self.addCleanup(temporary.cleanup)
        self.directory = Path(temporary.name)
        self.source = self.directory / ".env"
        self.target = self.directory / ".env.next"
        self.rollback = self.directory / ".env.rollback"
        self.data = SAMPLE + b"OPAQUE='synthetic-sentinel'\r\nGHAYL_DEFAULT_TENANT=demo"
        self.source.write_bytes(self.data)
        self.source.chmod(0o600)

    def invoke(self, ok, action, *files):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            status = convert.main([action, "dashboard", *map(str, files)])
        self.assertEqual(status, 0 if ok else 1, output.getvalue())
        for text in ("synthetic-sentinel", "invalid\nFSH", "api.example.invalid", str(self.directory)):
            self.assertNotIn(text, output.getvalue())
        self.assertFalse(list(self.directory.glob(".env-stage-*")))

    def test_verified_rollback_preserves_original(self):
        before = self.source.stat()
        self.invoke(True, "check", self.source)
        self.assertEqual(set(self.directory.iterdir()), {self.source})
        self.invoke(True, "convert", self.source, self.target)
        self.invoke(True, "verify", self.source, self.target)
        self.invoke(True, "restore", self.source, self.target, self.rollback)
        self.assertEqual(self.source.read_bytes(), self.data)
        self.assertEqual(self.source.stat().st_mtime_ns, before.st_mtime_ns)
        self.assertEqual(self.source.stat().st_mode, before.st_mode)
        self.assertEqual(self.target.read_bytes(), self.data.replace(b"FSH_", b"GHAYL_"))
        self.assertEqual(self.rollback.read_bytes(), self.data)
        if os.name == "posix":
            self.assertEqual(stat.S_IMODE(self.target.stat().st_mode), 0o600)
        self.invoke(False, "restore", self.source, self.target, self.rollback)

    def test_drift_and_overwrite_are_refused(self):
        self.target.write_bytes(b"synthetic-sentinel")
        self.target.chmod(0o600)
        self.invoke(False, "convert", self.source, self.source)
        self.invoke(False, "convert", self.source, self.target)
        self.invoke(False, "verify", self.source, self.target)
        self.invoke(False, "restore", self.source, self.target, self.rollback)
        self.invoke(False, "check", self.directory / "synthetic-sentinel")
        self.invoke(False, "check", self.directory)
        self.assertEqual(self.target.read_bytes(), b"synthetic-sentinel")
        self.assertFalse(self.rollback.exists())

    def test_no_execution_or_value_output(self):
        for payload in (b"X=$(touch synthetic-sentinel)", b"FSH_DEFAULT_LANGUAGE=synthetic-sentinel",
                        b"synthetic-sentinel", b"GHAYL_API_URL=synthetic-sentinel", b"\xff"):
            self.source.write_bytes(self.data + b"\n" + payload)
            with patch("os.system", side_effect=AssertionError), patch("subprocess.Popen", side_effect=AssertionError):
                self.invoke(False, "convert", self.source, self.target)
            self.assertFalse(self.target.exists())

    def test_reference_attacks_and_failed_publication(self):
        with patch("os.fsync", side_effect=OSError("synthetic-sentinel")):
            self.invoke(False, "convert", self.source, self.target)
        self.assertFalse(self.target.exists())
        self.invoke(False, "convert", self.source, self.directory.parent / ".env.next")
        os.link(self.source, self.rollback)
        self.invoke(False, "convert", self.source, self.target)
        self.assertFalse(self.target.exists())

    def test_link_detection_without_link_privileges(self):
        for kind, flags in ((stat.S_IFLNK, 0), (stat.S_IFREG, stat.FILE_ATTRIBUTE_REPARSE_POINT)):
            info = type("File", (), {"st_mode": kind, "st_file_attributes": flags})()
            self.assertFalse(convert.plain(info))

    def test_actual_symlinks(self):
        try:
            self.target.symlink_to(self.source)
        except OSError as error:
            if getattr(error, "winerror", 0) == 1314:
                self.skipTest("Windows account lacks symlink privilege")
            raise
        self.invoke(False, "convert", self.target, self.rollback)
        self.invoke(False, "convert", self.source, self.target)
        self.assertEqual(self.source.read_bytes(), self.data)
        self.assertFalse(self.rollback.exists())
        alias = self.directory / "alias"
        alias.symlink_to(self.directory, target_is_directory=True)
        self.invoke(False, "check", alias / ".env")

    @unittest.skipUnless(os.name == "nt", "Windows reparse point enforcement")
    def test_directory_junction(self):
        import _winapi

        real = self.directory / "real"
        real.mkdir()
        file = real / "example"
        file.write_bytes(self.data)
        alias = self.directory / "alias"
        _winapi.CreateJunction(str(real), str(alias))
        try:
            self.assertTrue(alias.is_junction())
            self.invoke(False, "check", alias / "example")
            self.assertEqual(file.read_bytes(), self.data)
        finally:
            if alias.is_junction():
                alias.rmdir()

    @unittest.skipUnless(os.name == "posix", "POSIX permission enforcement")
    def test_posix_modes(self):
        self.source.chmod(0o644)
        self.invoke(False, "check", self.source)
        self.source.chmod(0o400)
        self.invoke(True, "convert", self.source, self.target)
        self.assertEqual(stat.S_IMODE(self.target.stat().st_mode), 0o400)
        self.directory.chmod(0o755)
        self.invoke(False, "check", self.source)


if __name__ == "__main__":
    unittest.main()
