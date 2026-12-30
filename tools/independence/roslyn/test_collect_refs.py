"""Negative controls for the offline inventory builder. No SDK or package feed required."""
from pathlib import Path
import hashlib
import json
import subprocess
import tempfile
import unittest

import collect_refs as inventory


class CompileMetadataTests(unittest.TestCase):
    project = "src/Example/Example.csproj"
    package = "example/1.2.3"
    assembly = "lib/net11.0/Example.dll"

    def git(self, *args):
        return subprocess.check_output(["git", "-C", self.checkout, *args]).decode().strip()

    def setUp(self):
        store = tempfile.TemporaryDirectory()
        self.addCleanup(store.cleanup)
        self.root = Path(store.name).resolve()
        self.checkout = self.root / "source"
        self.cache = self.root / "package-cache"
        project = self.checkout / self.project
        self.assets = project.parent / "obj" / "project.assets.json"
        self.assets.parent.mkdir(parents=True)
        project.write_text("<Project/>", encoding="utf-8")
        self.git("init", "--quiet")
        self.git("add", "--", self.project)
        tree = self.git("write-tree")
        self.revision = self.git("-c", "user.name=Inventory", "-c", "user.email=offline@example.invalid",
                                 "-c", "commit.gpgSign=false", "commit-tree", tree, "-m", "Control")
        self.dll = self.cache / self.package / self.assembly
        self.dll.parent.mkdir(parents=True)
        # The collector must hash opaque bytes. The separate Roslyn stage requires valid PE data.
        self.dll.write_bytes(b"metadata-boundary")
        self.record = {
            "project": {"restore": {"projectPath": str(project)}},
            "targets": {"net11.0": {"Example/1.2.3": {"type": "package", "compile": {self.assembly: {}}}}},
            "libraries": {"Example/1.2.3": {"type": "package", "path": self.package, "sha512": "archived"}},
        }
        self.write_assets()

    def write_assets(self):
        self.assets.write_text(json.dumps(self.record), encoding="utf-8")

    def collect(self, aliases=None):
        return inventory.read_catalog(self.checkout, self.revision, self.cache, aliases)

    def test_replay_and_change_detection(self):
        first = self.collect()
        self.assertEqual(first, self.collect())
        path = self.package + "/" + self.assembly
        self.assertEqual([path], first["projects"][self.project]["references"])
        self.assertEqual(hashlib.sha256(self.dll.read_bytes()).hexdigest(), first["assemblies"][path]["sha256"])
        self.dll.write_bytes(b"different metadata")
        self.assertNotEqual(first, self.collect())

    def test_reject_revision_drift(self):
        with self.assertRaises(ValueError):
            inventory.read_catalog(self.checkout, "HEAD", self.cache)
        (self.checkout / self.project).write_text("<Project>changed</Project>", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "declarations differ"):
            self.collect()

    def test_refuse_different_owner_and_absent_inventory(self):
        self.record["project"]["restore"]["projectPath"] = "src/Other/Other.csproj"
        self.write_assets()
        with self.assertRaisesRegex(ValueError, "different project"):
            self.collect()
        self.assets.unlink()
        with self.assertRaisesRegex(ValueError, "No restored"):
            self.collect()

    def test_reject_wrong_package_and_duplicate_keys(self):
        self.record["libraries"]["Example/1.2.3"]["path"] = "different/1.2.3"
        self.write_assets()
        with self.assertRaisesRegex(ValueError, "identity mismatch"):
            self.collect()
        self.assets.write_bytes(b'{"project":1,"project":2}')
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            self.collect()

    def test_only_namespace_imports(self):
        path = self.assets.parent / "Release" / "net11.0" / "Example.GlobalUsings.g.cs"
        path.parent.mkdir(parents=True)
        path.write_text("// SDK\nglobal using global::System.Linq;\n", encoding="utf-8")
        self.assertEqual(["System.Linq"], self.collect()["projects"][self.project]["globalNamespaces"])
        path.write_text("global using System; public class Added {}", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Non-standard"):
            self.collect()

    def test_reject_path_traversal_before_any_access(self):
        for path in ["../a", "X:/a", "/a", "a//b", "a/./b", "a/.. /b", r"a\..\b", "x:y"]:
            with self.subTest(path=path), self.assertRaisesRegex(ValueError, "Invalid path component"):
                inventory.under(self.root, path)

    def test_reject_invented_and_shadowed_proxies(self):
        aliases = self.root / "proxies.json"
        for source, destination in [(self.project, self.project), ("Other.csproj", "Missing.csproj")]:
            aliases.write_text(json.dumps({source: destination}), encoding="utf-8")
            with self.subTest(source=source), self.assertRaisesRegex(ValueError, "proxy mapping"):
                self.collect(aliases)

    def test_static_inventory_requires_one_target(self):
        self.record["targets"]["net10.0"] = {}
        self.write_assets()
        with self.assertRaisesRegex(ValueError, "single supported"):
            self.collect()


if __name__ == "__main__":
    unittest.main()
