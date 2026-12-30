"""Offline controls for keeping the previous-version verifier out of the current build."""
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch

from evidence import RehearsalError
from run import HERE, OLD_PROBE, OLD_TREE, PROBE_DIR, probe_build


class ProbeIsolationTests(TestCase):
    def test_current_binary_never_reads_the_previous_probe(self):
        with patch("run.check_revision") as version, patch("run.call") as command:
            self.assertEqual([HERE / "probe/Probe.csproj"], probe_build(Path("candidate"), False))
            version.assert_not_called()
            command.assert_not_called()
        for name in ("Probe.csproj", "Probe.cs"):
            data = (HERE / "probe" / name).read_text(encoding="utf-8")
            self.assertNotIn("PREVIOUS_INSTALLATION", data)
            self.assertNotIn("PreviousInstallation", data)

    def test_a_label_swap_is_not_a_compatibility_mode(self):
        for label, previous in (("baseline", False), ("candidate", True), ("operator", True)):
            with self.subTest(label=label), self.assertRaises(RehearsalError):
                probe_build(Path(label), previous)

    @patch("run.call", return_value=OLD_TREE.encode())
    @patch("run.check_revision")
    def test_pinned_revision_and_folder_are_both_required(self, version, command):
        with TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            historical = root / "previous-probe"
            sources = historical / PROBE_DIR
            sources.mkdir(parents=True)
            for f in ("Probe.csproj", "Probe.cs"):
                (sources / f).touch()
            self.assertEqual([sources / "Probe.csproj", "-p:PreviousInstallation=true"],
                             probe_build(root / "baseline", True))
            version.assert_called_once_with(historical, OLD_PROBE)
            command.assert_called_once_with(["git", "-C", historical, "rev-parse", "HEAD:" + PROBE_DIR])
            (sources / "External.targets").touch()
            with self.assertRaisesRegex(RehearsalError, "inputs"):
                probe_build(root / "baseline", True)
            command.return_value = b"0" * 40
            with self.assertRaisesRegex(RehearsalError, "tree"):
                probe_build(root / "baseline", True)

    def test_previous_project_cannot_be_used_if_revision_check_fails(self):
        with patch("run.check_revision", side_effect=RehearsalError("revision")), patch("run.call") as read:
            with self.assertRaisesRegex(RehearsalError, "revision"):
                probe_build(Path("baseline"), True)
            read.assert_not_called()
