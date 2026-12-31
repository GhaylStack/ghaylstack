"""Exercise file reads used by the offline restore and package ledgers."""
from pathlib import Path, PureWindowsPath
import os
import tempfile
import unittest

from model import _windows_volume, read_local


class LocalInputTests(unittest.TestCase):
    def setUp(self):
        base = Path(tempfile.gettempdir()).resolve()
        if os.name == "nt" and len(base.drive) == 2:
            base = Path("\\\\?\\" + str(base))
        pointer = tempfile.TemporaryDirectory(dir=base)
        self.addCleanup(pointer.cleanup)
        self.raw = Path(pointer.name)
        self.root = Path(pointer.name.removeprefix("\\\\?\\") if os.name == "nt" else pointer.name)

    def test_long_restore_file_and_explicit_local_root_supply_identical_bytes(self):
        name = "Contracts/" * 23 + "obj/Contracts.csproj.nuget.dgspec.json"
        self.assertGreater(len(str(self.root / name)), 260)
        target = self.raw / name
        target.parent.mkdir(parents=True)
        payload = b'{"format":1}\r\n'
        target.write_bytes(payload)
        self.assertEqual(read_local(self.raw, name), payload)
        self.assertEqual(read_local(self.root, name), payload)
        with self.assertRaises(FileNotFoundError):
            read_local(self.root, name + ".missing")

    def test_only_absolute_drive_paths_receive_an_extended_prefix(self):
        normal = PureWindowsPath("D:/offline/inputs")
        extended = PureWindowsPath(r"\\?\D:\offline\inputs")
        self.assertEqual(_windows_volume(normal), extended)
        self.assertEqual(_windows_volume(extended), extended)
        for value in (r"D:relative", r"\\server\share\pkg", r"\\?\UNC\server\share\pkg",
                      r"\\.\D:\pkg", r"\\?\D:\archive\..\pkg", r"\pkg"):
            with self.subTest(value=value), self.assertRaisesRegex(ValueError, "absolute local drive"):
                _windows_volume(PureWindowsPath(value))

    def test_short_local_input_preserves_original_bytes(self):
        (self.raw / "data").write_bytes(bytes(range(256)))
        self.assertEqual(read_local(self.root, "data"), bytes(range(256)))

    def test_never_descend_outside_the_supplied_directory(self):
        for value in ("", "/root", "..", "obj/../data", r"obj\data", "C:/data", "data:other", "a//b"):
            with self.subTest(value=value), self.assertRaisesRegex(ValueError, "unsafe relative path"):
                read_local(self.root, value)

    def test_resolved_target_must_remain_under_its_own_root(self):
        inside = self.raw / "parent"
        outside = self.raw / "parent-other"
        inside.mkdir()
        outside.mkdir()
        (outside / "data").write_bytes(b"outside")
        try:
            (inside / "points-out").symlink_to(outside, target_is_directory=True)
        except OSError as exc:
            if os.name == "nt" and getattr(exc, "winerror", None) == 1314:
                self.skipTest("This host requires elevation to create a symbolic link")
            raise
        with self.assertRaisesRegex(ValueError, "external linked file"):
            read_local(self.root / "parent", "points-out/data")
