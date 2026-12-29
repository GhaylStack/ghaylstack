"""Constrain diagnostics to known project services, bounded codes and lifecycle states."""
import contextlib
import io
import json
import unittest
from unittest.mock import Mock

from proof import Deployment


class Diagnostics(unittest.TestCase):
    def test_only_fixed_fields_leave_the_process(self):
        for field, unsafe in (("Status", "sensitive"), ("ExitCode", "sensitive"),
                              ("service", "sensitive"), ("project", "sensitive"), (None, None)):
            job = Mock(project="local", compose=[])
            labels = {"com.docker.compose.project": "local", "com.docker.compose.service": "api"}
            state = {"ExitCode": 1, "Status": "exited", "Error": "sensitive"}
            if field in state:
                state[field] = unsafe
            elif field:
                labels["com.docker.compose." + field] = unsafe
            item = {"Config": {"Labels": labels, "Env": ["sensitive"]}, "State": state}
            job.docker.side_effect = [b"a" * 64, json.dumps([item]).encode()]
            with contextlib.redirect_stdout(io.StringIO()) as out:
                if field:
                    with self.assertRaises(Exception):
                        Deployment.report_states(job)
                    self.assertEqual(out.getvalue(), "")
                else:
                    Deployment.report_states(job)
                    self.assertEqual(json.loads(out.getvalue()),
                                     {"step": "diagnostic-api", "ok": False, "exit": 1, "status": "exited"})


if __name__ == "__main__":
    unittest.main()
