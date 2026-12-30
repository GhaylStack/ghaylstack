"""Offline conformance tests for the compiled registration reader."""
import json
from pathlib import Path
import subprocess
import unittest

PROBE = Path(__file__).resolve().parent / "bin/Release/net11.0/ContractProbe.dll"
MEMBERS = "typeof(Example.AlphaModule).Assembly, typeof(BetaModule).Assembly"


class RegistrationTests(unittest.TestCase):
    def invoke(self, source, expected=None):
        result = subprocess.run(["dotnet", str(PROBE), "registrations"], text=True,
                                input=source, capture_output=True, encoding="utf-8")
        if expected is None:
            self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
            self.assertFalse(result.stdout.strip())
            self.assertIn("Review host assembly discovery", result.stderr)
        else:
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(json.loads(result.stdout), expected)

    def test_supported_hosts(self):
        for source in (
            f"var moduleAssemblies = new Assembly[] {{ {MEMBERS}, }}; builder.AddModules(moduleAssemblies);",
            f"builder.AddModules({MEMBERS});",
            f"class Host {{ void Start() {{ Assembly[] modules = [{MEMBERS}]; services.EnableMediator(modules); builder.AddModules(modules); }} }}",
            f'// builder.AddModules(unknown);\nvar text = "builder.AddModules(other)"; builder.AddModules({MEMBERS});',
        ):
            with self.subTest(source=source):
                self.invoke(source, ["AlphaModule", "BetaModule"])

    def test_ambiguous_or_partial_coverage(self):
        for source in (
            "// builder.AddModules(typeof(ShadowModule).Assembly);",
            "builder.AddModules();",
            "builder.AddModules(types);",
            "builder.AddModules(typeof(Foo).Assembly);",
            f"builder.AddModules({MEMBERS}, Other());",
            f"builder.AddModules({MEMBERS}, typeof(BetaModule).Assembly);",
            f"builder.AddModules({MEMBERS}); builder.AddModules({MEMBERS});",
            f"Assembly[] modules = [{MEMBERS}]; modules[0] = other; builder.AddModules(modules);",
            f"Assembly[] modules = [{MEMBERS}, ..others]; builder.AddModules(modules);",
            f"Assembly[] modules = [{MEMBERS}]; Replace(modules); builder.AddModules(modules);",
            f"other.AddModules({MEMBERS});",
            f"builder?.AddModules({MEMBERS});",
            f"if (enabled) builder.AddModules({MEMBERS});",
            f"if (enabled) {{ builder.AddModules({MEMBERS}); }}",
            f"void NeverInvoked() {{ builder.AddModules({MEMBERS}); }}",
            f"#if FLAG\nbuilder.AddModules({MEMBERS});\n#endif",
        ):
            with self.subTest(source=source):
                self.invoke(source)


if __name__ == "__main__":
    unittest.main()
