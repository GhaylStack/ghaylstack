"""Local contracts for the read-only restore verifier. No production inputs."""

import json
import unittest

from evidence import RehearsalError
from native_schema import PREFIX, contract_sql, offsets


class CatalogVerification(unittest.TestCase):
    def test_reviewed_owners_and_history(self):
        self.assertEqual(13, len(PREFIX))
        self.assertEqual(59, sum(PREFIX.values()))

    def test_reject_missing_inputs_and_statements(self):
        sample = """    WITH managed AS (SELECT 1), expected(fact) AS (
              SELECT jsonb_array_elements($gs_expected$[["t","Item",true]]$gs_expected$::jsonb)
            ), actual(fact) AS (SELECT fact FROM expected)
            (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)
        """
        check = contract_sql(sample)
        self.assertTrue(check.startswith(b"BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;"))
        self.assertTrue(check.strip().endswith(b"ROLLBACK;"))
        for corrupted in ["", sample * 2, sample.replace("Item", "Item\nbroken"),
                          sample.replace("SELECT 1", "SELECT 1; COMMIT"),
                          sample.replace("SELECT 1", "\\q"), sample.replace('"t"', '"bad"')]:
            with self.assertRaises((ValueError, RehearsalError)):
                contract_sql(corrupted)

    def test_never_report_private_fact_values(self):
        digest = "7" * 64
        self.assertEqual((0, []), offsets(json.dumps([0, [], [digest]])))
        self.assertEqual((1, [1]), offsets(json.dumps([1, [digest], ["b" * 64, digest]])))
        for value in ([1, ["hidden"], [digest]], [1, [digest], ["b" * 64]],
                      [-1, [], [digest]], [True, [], [digest]], [1, [], []],
                      [1, [], ["hidden"]], [1, [], [digest], "hidden"]):
            with self.assertRaises(RehearsalError) as raised:
                offsets(json.dumps(value))
            self.assertNotIn("hidden", str(raised.exception))
