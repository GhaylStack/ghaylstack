"""Acceptance tests for cross-owner admission and reversible states."""
import unittest

import generate


class SchemaAdmission(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.owners = generate.read_contract("transitions")["owners"]
        cls.sources = generate.compile_all()

    def test_complete_resource_inventory(self):
        self.assertEqual(204, len(self.sources))
        self.assertEqual(72, sum(n.endswith(".check.sql") for n in self.sources))
        for path, body in self.sources.items():
            if path.startswith("Sql/"):
                for marker in ("$EF$", "$gs_nested$", "$gs_preflight$", "DROP EXTENSION"):
                    self.assertNotIn(marker, body, path)

    def test_preflight_sees_ownership_before_image_conversion(self):
        owner = self.owners["CatalogDbContext"]
        self.assertIsNone(generate.future_ownership(owner, 0))
        for step in (3, 4):
            sql = generate.future_ownership(owner, step)
            self.assertIn('"catalog"."Products"', sql)
            self.assertNotIn('"catalog"."ProductImages"', sql)
            self.assertIn("offline reconciliation", sql)
        for step in (5, 6, 7):
            self.assertIn('"catalog"."ProductImages"', generate.future_ownership(owner, step))
        for step in (8, 9, 10):
            self.assertIsNone(generate.future_ownership(owner, step))

    def test_guards_only_query_existing_columns_and_never_write(self):
        for owner in self.owners.values():
            for prefix in range(len(owner["ids"]) + 1):
                sql = generate.future_ownership(owner, prefix)
                if sql:
                    self.assertNotRegex(sql, r"\b(ALTER|LOCK|INSERT|UPDATE|DELETE|DROP|TRUNCATE|COMMIT)\b")
            self.assertIsNone(generate.future_ownership(owner, len(owner["ids"])))
        chat = self.owners["ChatDbContext"]
        self.assertIn('"IsMuted" IS DISTINCT FROM FALSE', generate.future_ownership(chat, 6))
        self.assertNotIn('"IsMuted"', generate.future_ownership(chat, 5))

    def test_eventing_requires_exact_shape_before_transfers(self):
        source = self.sources["Sql/IdentityDbContext.08.up.sql"]
        for prefix in (0, 1, 2):
            check = self.sources[f"Sql/EventingDbContext.{prefix:02}.check.sql"]
            self.assertLess(source.index(check), source.index('INSERT INTO "framework"'))
        self.assertLess(source.index('LOCK TABLE "framework"'), source.index("EXECUTE $gs_validate$"))
        self.assertIn("requires consistent local Eventing", source)
        self.assertLess(source.rindex("transfer'"), source.index('DROP TABLE "identity"'))

    def test_reverse_does_not_imply_restored_history(self):
        queues = self.sources["Sql/IdentityDbContext.08.down.sql"]
        self.assertLess(queues.index("Restore the verified backup"), queues.index("CREATE TABLE"))
        claims = self.sources["Sql/IdentityDbContext.10.down.sql"]
        self.assertLess(claims.index("verified restore"), claims.index("DROP INDEX"))

    def test_generated_statements_cannot_change_shared_history(self):
        for name, body in self.sources.items():
            if name.endswith(".sql"):
                self.assertNotRegex(body, r'(?i)\b(insert into|delete from|update|drop table|alter table)\s+(?:"?public"?\.)?"__EFMigrationsHistory"')

    def test_incompatible_claims_stop_before_retiring_queues(self):
        owner = self.owners["IdentityDbContext"]
        for prefix in range(1, 10):
            sql = generate.forward_guard(owner, prefix)
            self.assertIn("non-identical metadata", sql)
            self.assertNotIn("DELETE FROM", sql)
            self.assertNotIn("LOCK TABLE", sql)
        self.assertNotIn("RoleClaims", generate.forward_guard(owner, 0))
        self.assertNotIn("RoleClaims", generate.forward_guard(owner, 10))

    def test_only_target_ownership_controls_empty_rollback(self):
        sql = generate.empty_owner(self.owners["WebhookDbContext"])
        self.assertIn('"webhooks"."Subscriptions"', sql)
        self.assertIn('"webhooks"."Deliveries"', sql)
        self.assertNotIn('"audit"', sql)
        self.assertNotIn("DROP", sql)
        self.assertIn("Restore the verified backup", sql)
