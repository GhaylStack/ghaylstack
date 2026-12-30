"""Offline controls for independent reconciliation of recorded method matches."""
import copy
import unittest

from verify_records import origin_counts, reference_key, verify_candidate


def method(line):
    return {"firstLine": line, "tokens": 72, "alpha": "signature"}


class WitnessTests(unittest.TestCase):
    def setUp(self):
        self.refs = {}
        for revision, path, operations in (("A", "One.cs", None), ("B", "Two.cs", "call"),
                                          ("C", "Two.cs", "call")):
            source = dict(commit=revision, path=path, blob="same", sha256="source",
                          operations=operations, bodies=[method(11), method(11), method(24)])
            self.refs[reference_key(source)] = source
        self.counts = origin_counts(self.refs)
        self.hit = dict(line=101, tokens=72, reference=dict(commit="C", path="Two.cs", blob="same"),
                        referenceLine=24, alpha="signature", distinctOrigins=2, semanticVariants=2,
                        matchedOccurrences=9, revisionPaths=3)
        self.row = dict(file=dict(bodies=[method(101)]), signal="BODY", best=None, clones=[self.hit])

    def check(self):
        verify_candidate(self.row, self.refs, self.counts)

    def test_revision_replay_and_same_line_bodies(self):
        self.check()
        self.assertEqual({"distinctOrigins": 2, "matchedOccurrences": 9,
                          "semanticVariants": 2, "revisionPaths": 3}, self.counts["signature"])

    def test_conflicting_totals(self):
        for field in self.counts["signature"]:
            for value in (0, True, 2.0, None, "2", -1):
                with self.subTest(field=field, value=value), self.assertRaisesRegex(ValueError, "witness"):
                    verify_candidate(dict(self.row, clones=[dict(self.hit, **{field: value})]),
                                     self.refs, self.counts)

    def test_unreported_or_duplicated_hit(self):
        for matches in ([], [self.hit, self.hit]):
            with self.subTest(count=len(matches)), self.assertRaisesRegex(ValueError, "method match"):
                verify_candidate(dict(self.row, signal="UNVERIFIED", clones=matches), self.refs, self.counts)

    def test_same_line_candidate_occurrences_must_survive(self):
        self.row["file"]["bodies"].append(method(101))
        with self.assertRaisesRegex(ValueError, "method match"):
            self.check()
        self.row["clones"].append(copy.deepcopy(self.hit))
        self.check()

    def test_reference_line_consistency(self):
        self.hit["referenceLine"] = 20
        with self.assertRaisesRegex(ValueError, "body digest"):
            self.check()

    def test_legacy_rows_have_no_schema_two_fields(self):
        with self.assertRaisesRegex(ValueError, "schema"):
            verify_candidate(self.row, self.refs)
        for key in ("alpha", "matchedOccurrences", "revisionPaths", "semanticVariants"):
            self.hit.pop(key)
        verify_candidate(self.row, self.refs)

    def test_unmatched_body_is_not_a_witness(self):
        self.row["file"]["bodies"].append(dict(method(99), alpha="unrelated"))
        self.check()


if __name__ == "__main__":
    unittest.main()
