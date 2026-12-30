"""Keep a failed historic restore visible and prevent all later rehearsal steps."""
from pathlib import Path
from subprocess import CompletedProcess
from unittest import TestCase
from unittest.mock import patch

from evidence import RehearsalError
from run import build


class RestoreAuditTests(TestCase):
    def test_advisory_blocks_the_first_build_without_retry_or_downgrade(self):
        for baseline in (True, False):
            for code in (b"NU1900", b"NU1903", b"NU1905"):
                with self.subTest(baseline=baseline, code=code):
                    name = "baseline" if baseline else "candidate"
                    failure = CompletedProcess([], 1, b"", b"restore " + code)
                    with patch("run.probe_build", return_value=[]), \
                            patch("run.subprocess.run", return_value=failure) as command:
                        with self.assertRaisesRegex(RehearsalError, code.decode("ascii")):
                            build(Path(name), Path("output"), baseline=baseline)
                    command.assert_called_once()
                    arguments = command.call_args.args[0]
                    self.assertEqual(["dotnet", "publish"], arguments[:2])
                    self.assertIn("-p:NuGetAudit=true", arguments)
                    self.assertIn("-p:NuGetAuditMode=all", arguments)
                    self.assertIn("-p:NuGetAuditLevel=low", arguments)
                    self.assertIn("-warnaserror", arguments)
                    for arg in map(str, arguments):
                        self.assertNotIn("WarningsNotAsErrors", arg)
                        self.assertNotIn("NoWarn", arg)
