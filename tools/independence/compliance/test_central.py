"""Synthetic central version imports. No MSBuild evaluation or filesystem lookup."""
from pathlib import Path
import unittest
from unittest.mock import patch

from dotnet import declared, dotnet, verify_spec
from model import Report, encode
from test_compliance import mock_tree


SRC = "src/Directory.Packages.props"
SCHEMA = "tools/independence/schema/model"
CONTRACT = "tools/independence/contracts"
PROPS = "/Directory.Packages.props"
PROJECT = '<Project><ItemGroup><PackageReference Include="Demo" /></ItemGroup></Project>'
VERSIONS = ('<Project><ItemGroup><PackageVersion Include="Demo" Version="1.2.3" />'
            '<PackageVersion Include="Extra"><Version>4.5.6</Version></PackageVersion></ItemGroup></Project>')
IMPORT = '<Import Project="../../../../src/Directory.Packages.props" />'
DEFAULT = """<PropertyGroup>
    <SubjectRoot Condition="'$(SubjectRoot)' == ''">$(MSBuildThisFileDirectory)../../..</SubjectRoot>
    </PropertyGroup>"""
SUBJECT = '<Import Project="$(SubjectRoot)/src/Directory.Packages.props" />'


def fixture(directory=SCHEMA, body=IMPORT, versions=VERSIONS):
    project = directory + ("/ContractProbe.csproj" if directory == CONTRACT else "/SchemaReader.csproj")
    return project, {project: PROJECT, directory + PROPS: f"<Project>{body}</Project>", SRC: versions}


class CentralTests(unittest.TestCase):
    def test_relative_forwarders_and_contract_default_require_exact_restore_versions(self):
        for directory, body in ((SCHEMA, IMPORT), (CONTRACT, DEFAULT + SUBJECT)):
            project, files = fixture(directory, body)
            if directory == SCHEMA:
                files[SRC] = r'<Project><Import Project="..\versions\Directory.Packages.props" /></Project>'
                files["versions" + PROPS] = VERSIONS
            with self.subTest(directory=directory), patch("dotnet.read_local", side_effect=AssertionError):
                refs, links, central = declared(Report(mock_tree(files)))
                self.assertEqual(refs[project], {"Demo": "1.2.3"})
                self.assertEqual(central[project], {"demo": "1.2.3", "extra": "4.5.6"})
                root = Path.cwd()
                path = str(root / project)
                direct = {"target": "Package", "version": "[1.2.3, )"}
                versions = {"Demo": "1.2.3", "Extra": "4.5.6"}
                spec = {"restore": {"projectPath": path, "frameworks": {"net11.0": {}}},
                        "frameworks": {"net11.0": {"dependencies": {"Demo": direct},
                                                  "centralPackageVersions": versions}}}
                args = root, path, spec, refs, links, central, None
                self.assertEqual(verify_spec(*args), project)
                versions["Extra"] = "4.5.7"
                with self.assertRaisesRegex(ValueError, "central-version-mismatch"):
                    verify_spec(*args)
                direct["version"] = "1.2.4"
                with self.assertRaisesRegex(ValueError, "requested-version-mismatch"):
                    verify_spec(*args)

    def test_only_contract_default_can_use_subject_root(self):
        for directory, body in ((CONTRACT, SUBJECT), (SCHEMA, DEFAULT + SUBJECT),
                                (CONTRACT, DEFAULT.replace("../../..", "../..") + SUBJECT),
                                (CONTRACT, DEFAULT + "<!--" + SUBJECT + "-->"),
                                (CONTRACT, "<PropertyGroup><Text>$(SubjectRoot)/src/Directory.Packages.props"
                                           "</Text></PropertyGroup>")):
            with self.subTest(body=body, directory=directory):
                self.assert_unverified(*fixture(directory, body))

    def test_unsafe_ambiguous_conditional_or_missing_import(self):
        for body in (IMPORT + IMPORT, IMPORT.replace("Import ", 'Import Condition="true" '),
                     IMPORT.replace("Import ", 'other:Import xmlns:other="urn:other" '),
                     f"<ImportGroup>{IMPORT}</ImportGroup>", IMPORT + "<ItemGroup/>",
                     IMPORT.replace("../../../../src", "../../../../missing"),
                     IMPORT.replace("../../../../src", "../../../../../src"),
                     IMPORT.replace("../../../../src", "$(Path)/src"),
                     IMPORT.replace("../../../../src", "/src"),
                     IMPORT.replace("../../../../src", "C:/src"),
                     IMPORT.replace("../../../../src", "../../../../*"),
                     IMPORT.replace("../../../../src", ".")):
            with self.subTest(body=body):
                self.assert_unverified(*fixture(body=body))

    def test_cycles_and_incomplete_or_conflicting_metadata(self):
        for versions in ('<Project><Import Project="../tools/independence/schema/model/Directory.Packages.props" />'
                         '</Project>', "<Project/>", VERSIONS.replace('Version="1.2.3"', ""),
                         VERSIONS.replace("1.2.3", "$(Selected)"), VERSIONS.replace("Extra", "dEmO"),
                         VERSIONS.replace("Demo", "Other"),
                         VERSIONS.replace("<ItemGroup>", '<ItemGroup Condition="x">')):
            with self.subTest(versions=versions):
                self.assert_unverified(*fixture(versions=versions))

    def assert_unverified(self, project, files):
        package = {"Demo": {"type": "Direct", "requested": "1.2.3", "resolved": "1.2.3"}}
        files[project.rsplit("/", 1)[0] + "/packages.lock.json"] = encode(
            {"version": 2, "dependencies": {"net11.0": package}})
        report = Report(mock_tree(files))
        refs, links, central = declared(report)
        self.assertIsNone(central[project])
        with self.assertRaisesRegex(ValueError, "unverified-central-packages"):
            verify_spec(Path.cwd(), str(Path.cwd() / project), {}, refs, links, central, None)
        report = Report(mock_tree(files))
        dotnet(report)
        self.assertEqual(report.rows["restores"], [(project, "unverified-central-packages", 0, "")])
        self.assertIn("unverified-central-packages", report.coverage()["gaps"])
