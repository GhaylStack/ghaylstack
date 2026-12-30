"""Negative controls for the fixed-target recovery driver. No network or database."""

from pathlib import Path
import json
from unittest import TestCase
from unittest.mock import Mock
from dedicated import (Copy, DB, TARGETS, OWNERS, assert_routes, database, digest, integrity,
                       password_for, principal, required_history, restore, target)
from evidence import RehearsalError, migrations


class DedicatedRehearsal(TestCase):
    def setUp(self):
        self.keys = {k: str(i+1)*48 for i,k in enumerate(OWNERS)}
        self.entries = tuple(Copy(k, value, digest(value)) for k in TARGETS
                             for value in [b"PGDMP" + k.encode()*500])

    def test_fixed_ownership(self):
        root = Path(__file__).resolve().parents[3]
        ids = migrations(root)
        inventory = required_history(root, ids)
        self.assertEqual([59, 47, 47], [len(inventory[name]) for name in TARGETS])
        with self.assertRaises(RehearsalError):
            required_history(root, ids[:-1])

    def test_routes_reject_environment_values(self):
        self.assertEqual(database("root"), DB)
        for name in ["", "..", "localhost", "acme;"]:
            with self.assertRaises(RehearsalError):
                database(name)
        with self.assertRaises(RehearsalError):
            principal("root")
        for value in ["", "x"*48, "0"*47+"'", "2"*48]:
            with self.assertRaises(RehearsalError):
                password_for({**self.keys, "acme": value}, "acme")

    def test_cross_database_and_configuration_rejected(self):
        rows = [[k, k, target(self.keys, k)] for k in OWNERS] + [["root","root",""]]
        server = Mock()
        def encoded():
            return b"\n".join(json.dumps(r).encode() for r in rows)
        expected = [b"f",b"t",b"f",b"f",b"f",b"t"]
        server.sql.side_effect = [encoded(), *expected]
        assert_routes(server, self.keys)
        for i in range(6):
            bad = list(expected)
            bad[i] = b"f" if bad[i] == b"t" else b"t"
            server.sql.side_effect = [encoded(), *bad]
            with self.assertRaises(RehearsalError):
                assert_routes(server, self.keys)
        for value in [target(self.keys, "globex"), "Host=example.invalid", ""]:
            rows[0][2] = value
            server.sql.side_effect = [encoded()]
            with self.assertRaises(RehearsalError) as err:
                assert_routes(server, self.keys)
            self.assertNotIn("Host=", str(err.exception))
            self.assertNotIn(self.keys["acme"], str(err.exception))

    def test_restore_checks_every_archive_before_opening_cluster(self):
        integrity(self.entries)
        wrong, second, third = self.entries
        invalid = [self.entries[:2], self.entries[::-1],
                   (wrong, second, Copy(third.name, second.payload, second.checksum)),
                   (wrong, second, Copy(third.name, third.payload + b"x", third.checksum))]
        for damaged in invalid:
            server = Mock()
            with self.assertRaises(RehearsalError):
                restore(server, damaged, self.keys)
            self.assertFalse(server.mock_calls)
        self.assertNotIn("PGDMP", repr(wrong))
