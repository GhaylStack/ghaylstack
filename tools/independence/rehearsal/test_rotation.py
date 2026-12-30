import base64
from copy import deepcopy
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

import rotation
from evidence import RehearsalError


def synthetic_sidecar():
    return json.dumps({
        "Ring": [base64.b64encode(b"local synthetic witness").decode()],
        "Assets": [{"Type": "image/png", "Key": name, "Bytes": "YQ=="} for name in rotation.INVENTORY]
    }).encode()


def state(marker):
    return {"counts": {rotation.TABLE: 3, "tenant.Tenants": 3},
            "tables": {rotation.TABLE: (3, marker), "tenant.Tenants": (3, "tenant")},
            "metadata": {"migration": "one"}, "external": "assets"}


def rows(marker):
    return {name: (name, marker + name) for name in rotation.INVENTORY}


class TransitionTests(unittest.TestCase):
    def test_exactly_one_reprotected_field_per_tenant(self):
        old, new = state("v1"), state("v2")
        before, after = rows("v1"), rows("v2")
        saved = deepcopy(new)
        rotation.rotation_only(old, new, before, after)
        self.assertEqual(saved, new)

    def test_rejects_row_loss_or_changes_outside_the_allowed_field(self):
        for mutation in [
            lambda s: s.update(external="other"),
            lambda s: s["metadata"].update(migration="changed"),
            lambda s: s["tables"].update({"tenant.Tenants": (3, "other")}),
            lambda s: s["tables"].update({rotation.TABLE: (2, "v2")}),
            lambda s: s["tables"].update({rotation.TABLE: (3, "v1")}),
            lambda s: s["counts"].update({rotation.TABLE: 4}),
        ]:
            changed = state("v2")
            mutation(changed)
            with self.assertRaises(RehearsalError):
                rotation.rotation_only(state("v1"), changed, rows("v1"), rows("v2"))

    def test_missing_stale_or_reassigned_subscription_fails(self):
        for patcher in [
            lambda data: data.pop("root"),
            lambda data: data.update({"root": ("root", "v1root")}),
            lambda data: data.update({"acme": ("globex", "v2acme")}),
            lambda data: data.update({"extra": ("extra", "v2extra")}),
        ]:
            changed = rows("v2")
            patcher(changed)
            with self.assertRaises(RehearsalError):
                rotation.rotation_only(state("v1"), state("v2"), rows("v1"), changed)

    def test_bindings_must_be_unique_and_complete(self):
        cluster = Mock()
        values = [json.dumps([name, "a" * 64, "b" * 64]) for name in rotation.INVENTORY]
        cluster.sql.return_value = "\n".join(values).encode()
        self.assertEqual(set(rotation.INVENTORY), set(rotation.bindings(cluster)))
        for variant in (values[:-1], values + values[0:1], values + [json.dumps(["other", "x", "y"])]):
            cluster.sql.return_value = "\n".join(variant).encode()
            with self.assertRaises(RehearsalError):
                rotation.bindings(cluster)

    def test_key_material_is_temporary_even_on_failure(self):
        with tempfile.TemporaryDirectory() as tmp:
            with self.assertRaisesRegex(RuntimeError, "synthetic stop"):
                with rotation.ring(tmp, synthetic_sidecar()) as folder:
                    self.assertEqual(Path(folder).parent.as_posix(), "/app")
                    local = Path(tmp) / Path(folder).name
                    self.assertEqual((local / "entry-0.xml").read_bytes(), b"local synthetic witness")
                    raise RuntimeError("synthetic stop")
            self.assertEqual([], list(Path(tmp).iterdir()))

    @patch.object(rotation.os, "getuid", return_value=1001, create=True)
    @patch.object(rotation.os, "getgid", return_value=1001, create=True)
    def test_operator_must_confirm_inventory_and_never_print_raw_responses(self, *_):
        cluster = Mock()
        values = [json.dumps([name, "a" * 64, "b" * 64]) for name in rotation.INVENTORY]
        cluster.sql.return_value = "\n".join(values).encode()
        cluster.invoke.return_value = b"plan complete rows=2 empty=0 already=0 pending=2"
        with tempfile.TemporaryDirectory() as tmp, patch("builtins.print") as output:
            with self.assertRaises(RehearsalError):
                rotation.transfer(cluster, tmp, synthetic_sidecar())
            output.assert_not_called()
            self.assertEqual([], list(Path(tmp).iterdir()))
        self.assertEqual(cluster.invoke.call_count, 1)
        self.assertEqual(cluster.invoke.call_args.args[1], ["GhaylStack.WebhookUpgrade.dll", "plan"])
        request = json.loads(cluster.invoke.call_args.args[4])
        self.assertEqual(request["Tenants"], rotation.INVENTORY)
        self.assertNotIn("GS_WEBHOOK_SNAPSHOT_PASSWORD", request)
        self.assertIn(b"REVOKE SELECT", cluster.sql.call_args.args[0])


if __name__ == "__main__":
    unittest.main()
