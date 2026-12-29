"""Exercise held-back publication paths without publishing, signing or contacting registries."""
from pathlib import Path
import unittest
import evidence
import nuget

ROOT = Path(__file__).resolve().parents[3]
FLOWS = ROOT/".github/workflows"


class InventoryTests(unittest.TestCase):
    def setUp(self):
        self.project = {"path":"/mnt/src/One.csproj"}
        self.report = dict(version=1,parameters="--vulnerable --include-transitive",
                           sources=["https://api.nuget.org/v3/index.json"],projects=[self.project])

    def inspect(self):
        return nuget.inspect(self.report,{"One.csproj"})

    def finding(self,group,level):
        self.project["frameworks"]=[{"framework":"net11.0",group:[{
            "id":"Test", "resolvedVersion":"1.0", "vulnerabilities":[{"severity":level,"advisoryurl":"test"}]}]}]

    def test_valid_scan_does_not_remove_original_direct_policy(self):
        self.assertEqual(0,self.inspect())
        self.finding("transitivePackages","Low")
        self.assertEqual(1,self.inspect())
        for level in ("Low","Moderate","High","Critical"):
            self.finding("topLevelPackages",level)
            with self.assertRaises(evidence.Failed):
                self.inspect()

    def test_transitive_high_and_critical_are_blocking(self):
        for level in ("high","Critical"):
            self.finding("transitivePackages",level)
            with self.assertRaises(evidence.Failed):
                self.inspect()

    def test_unknown_or_partial_reports_are_blocking(self):
        with self.assertRaises(evidence.Incomplete):
            nuget.inspect(self.report,{"One.csproj","Another.csproj"})
        self.finding("transitivePackages","Unknown")
        with self.assertRaises(evidence.Incomplete):
            self.inspect()
        self.report["projects"]=[]
        with self.assertRaises(evidence.Incomplete):
            self.inspect()

    def test_diagnostic_cannot_be_interpreted_as_a_clean_report(self):
        self.report["problems"]=[{"message":"network error"}]
        with self.assertRaises(evidence.Incomplete):
            self.inspect()


class ReleaseTests(unittest.TestCase):
    def test_no_legacy_writer_without_approval(self):
        for name in ("release-v1.0.2.yml","nuget-publish-v1.0.2.yml"):
            source=(FLOWS/name).read_text()
            self.assertIn("github.sha == 'c8b4c31e7d06aa97d5cd678dcf9ffc72e8ff6918'",source)
            self.assertIn("uses: ./.github/workflows/ghayl-independence-gate.yml",source)
            self.assertIn("publish: true",source)
            for job in source.partition("jobs:\n")[2].split("\n\n  "):
                if "contents: write" in job or "id-token: write" in job:
                    self.assertIn("historical-approval",job.split("permissions:")[0])

    def test_verify_both_images_before_credentials_and_push(self):
        source=(FLOWS/"backend.yml").read_text()
        self.assertIn("needs: [backend-ci, independence-dev]",source)
        self.assertIn("needs: [backend-ci, independence-release]",source)
        stage=source.split("  stage-dev-containers:\n")[1].split("  independence-dev:\n")[0]
        self.assertNotIn("packages: write",stage)
        self.assertNotIn("docker/login-action",stage)
        job=source.split("  publish-dev-containers:\n")[1].split("  independence-release:\n")[0]
        self.assertLess(job.index("approved-dev-images.sh verify"),job.index("docker/login-action"))
        self.assertLess(job.index("docker/login-action"),job.index("approved-dev-images.sh publish"))
        self.assertNotIn(" --push",job)
        self.assertNotIn("docker build",job)
        script=(ROOT/".github/scripts/approved-dev-images.sh").read_text()
        self.assertIn("skopeo copy --all --preserve-digests",script)
        self.assertNotIn(" --push",script)
        self.assertLess(script.index("    verify\n",script.index("  publish)")),script.index("skopeo copy"))
        self.assertIn('[[ "$GITHUB_REF" == refs/heads/main',script)

    def test_policy_anchor_and_typed_contract_are_mandatory(self):
        self.assertIn("vars.GHAYL_REVIEW_POLICY_SHA256",(FLOWS/"ghayl-independence-gate.yml").read_text())
        source=(FLOWS/"backend.yml").read_text()
        self.assertIn("tools/independence/gate/nuget.py",source)
        self.assertNotIn("vuln-transitive.txt || true",source)
