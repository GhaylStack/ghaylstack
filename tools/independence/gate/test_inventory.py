"""Keep the starter's published inventory references bound to their Git source."""

import hashlib
from pathlib import Path
import re
import subprocess
import unittest


ROOT = Path(__file__).resolve().parents[3]
INDEX = "licenses/current/"
NAMES = {"npm-licenses.csv", "nuget-licenses.csv"}


def git(*args):
    return subprocess.check_output(
        ["git", "--no-replace-objects", "--no-lazy-fetch", "-C", str(ROOT), *args]
    )


def parse_index(document):
    pins = [line for line in document.splitlines() if line.startswith("Source revision")]
    if len(pins) != 1 or not (source := re.fullmatch(r"Source revision `([a-f0-9]{40})`", pins[0])):
        raise ValueError("Expected one full inventory source revision")
    rows = {}
    for line in document.splitlines():
        if not line.startswith("| ") or "-licenses.csv" not in line or "](" in line:
            continue
        row = re.fullmatch(r"\| ([a-z]+-licenses\.csv) \| `([a-f0-9]{40})` \| `([a-f0-9]{64})` \|", line)
        if not row or row[1] in rows:
            raise ValueError("Invalid or repeated inventory reference")
        rows[row[1]] = row[2], row[3]
    if rows.keys() != NAMES:
        raise ValueError("Expected exactly the two tracked inventory references")
    return source[1], rows


def verify_raw(data, expected):
    # An object ID must come from the tree. Hashing with a text-mode subprocess would change CSV bytes.
    oid, payload = data
    if (oid, hashlib.sha256(payload).hexdigest()) != expected:
        raise ValueError("Stale inventory reference")


class InventoryBinding(unittest.TestCase):
    def test_current_tree_and_observed_source_agree_with_the_documented_bytes(self):
        source, references = parse_index(git("cat-file", "blob", "HEAD:" + INDEX + "README.md").decode("utf-8"))
        git("merge-base", "--is-ancestor", source, "HEAD")
        for name, expected in references.items():
            for commit in (source, "HEAD"):
                with self.subTest(file=name, commit=commit):
                    path = INDEX + name
                    fields = git("ls-tree", "-z", commit, "--", path).decode("ascii").split()
                    self.assertEqual(fields[:2], ["100644", "blob"])
                    self.assertEqual(fields[3:], [path + "\0"])
                    verify_raw((fields[2], git("cat-file", "blob", fields[2])), expected)
        changed = git(
            "diff", "--name-only", "--no-ext-diff", source, "HEAD", "--",
            "clients/*/package-lock.json", "clients/*/package.json", "*/Directory.Packages.props",
        )
        self.assertFalse(changed, "Reconcile the recorded inventories with updated dependency inputs")

    def test_missing_ambiguous_and_truncated_pins_are_rejected(self):
        source = "Source revision `" + "a" * 40 + "`"
        rows = ["| " + name + " | `" + "b" * 40 + "` | `" + "c" * 64 + "` |" for name in sorted(NAMES)]
        valid = "\n".join([source, *rows])
        self.assertEqual(set(parse_index(valid)[1]), NAMES)
        for invalid in (
            valid.replace("a" * 40, "a" * 12), valid.replace("c" * 64, "c" * 63),
            valid + "\n" + source, valid + "\n" + rows[0], valid.replace(rows[1], ""),
            valid.replace("npm-licenses.csv", "other-licenses.csv"),
        ):
            with self.assertRaises(ValueError):
                parse_index(invalid)

    def test_contents_and_object_id_must_both_match(self):
        raw = b"first,second\n"
        pair = "a" * 40, hashlib.sha256(raw).hexdigest()
        verify_raw((pair[0], raw), pair)
        for candidate in (("b" * 40, raw), (pair[0], raw.replace(b"\n", b"\r\n"))):
            with self.assertRaises(ValueError):
                verify_raw(candidate, pair)
