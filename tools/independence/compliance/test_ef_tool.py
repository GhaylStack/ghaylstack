"""Negative controls for the pinned, read-only tool inspection."""
import json
import unittest

import inspect_ef_tool as audit


class EfToolAuditTests(unittest.TestCase):
    def setUp(self):
        self.raw = (audit.ROOT / audit.MANIFEST).read_bytes()

    def test_reviewed_manifest(self):
        audit.validate_manifest(self.raw)

    def test_manifest_drift(self):
        for key, value in (("version", "11.0.0"), ("commands", ["other"]),
                           ("rollForward", True), ("rollForward", 0)):
            with self.subTest(key=key, value=value):
                document = audit.read_json(self.raw)
                document["tools"][audit.TOOL][key] = value
                with self.assertRaises(ValueError):
                    audit.validate_manifest(json.dumps(document).encode())

    def test_new_tool_or_ambiguous_manifest(self):
        data = audit.read_json(self.raw)
        data["tools"]["another"] = data["tools"][audit.TOOL]
        with self.assertRaises(ValueError):
            audit.validate_manifest(json.dumps(data).encode())
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            audit.read_json(b'{"commands": [], "commands": []}')

    def test_rejects_wrong_bytes_before_sdk_or_archive_inspection(self):
        for operation in (audit.inspect, audit.verify_bytes):
            with self.subTest(operation=operation.__name__):
                with self.assertRaisesRegex(ValueError, "Unexpected package bytes|reviewed archive"):
                    operation(b"PK\x03\x04")

    def test_invalid_revision_never_invokes_git(self):
        for invalid in ("HEAD", "f" * 39, "--help", "0" * 40 + ":path"):
            with self.assertRaisesRegex(ValueError, "full Git"):
                audit.manifest_at(invalid)

    def test_no_signature_or_nonzero_result(self):
        for status, text in ((1, ""), (0, ""), (0, "Signature type: Author\n"),
                             (0, "Signature type: Repository\n")):
            with self.assertRaises(ValueError):
                audit.parse_verification(text, status)

    def test_both_signer_certificates_and_no_warnings_required(self):
        # Parser cases only. A real SDK run is required to produce package evidence.
        parts = [f"Signature type: {kind}\n  SHA256 hash: {cert}\n"
                 for kind, cert in (("Author", audit.AUTHOR_CERT), ("Repository", audit.REPOSITORY_CERT))]
        log = "".join(parts)
        parsed = audit.parse_verification(log, 0)
        self.assertEqual(audit.AUTHOR_CERT.lower(), parsed["authorCertificateSha256"])
        for altered in (log + "warning NU3018", log + "warning", log + "NU1900", log + parts[1],
                        parts[1] + parts[0], log.replace(audit.AUTHOR_CERT, "0" * 64),
                        log.replace(audit.REPOSITORY_CERT, "0" * 64)):
            with self.assertRaises(ValueError):
                audit.parse_verification(altered, 0)
        with self.assertRaises(ValueError):
            audit.parse_verification(log, 1)


if __name__ == "__main__":
    unittest.main()
