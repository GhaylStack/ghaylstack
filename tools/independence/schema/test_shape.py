"""Offline replay and SQL contract tests. No connection or database driver is used."""

from copy import deepcopy
import hashlib
import json
import os
from pathlib import Path
import re
import unittest

if __package__:
    from . import shape
else:
    import shape


def _document(name, digest):
    root = os.environ.get("GS_SHAPE_SPEC") or Path(__file__).resolve().parent / "contracts"
    raw = (Path(root) / f"postgres-{name}.json").read_bytes()
    if hashlib.sha256(raw).hexdigest() != digest:
        raise ValueError("Unexpected declaration digest")
    return json.loads(raw)


def _facts(sql):
    return json.loads(sql.split("$gs_expected$")[1]) if "$gs_expected$" in sql else []


def _counts(rows):
    cols = [r for r in rows if r[0] == "c"]
    keys = [r for r in rows if r[0] == "k"]
    backing = {(k[1], k[2]) for k in keys if k[3] in ("p", "u")}
    indexes = [r for r in rows if r[0] == "i" and (r[1], r[2]) not in backing]
    return dict(tables=sum(r[0] == "t" for r in rows), columns=len(cols),
                nullableColumns=sum(c[5] for c in cols), primaryKeys=sum(k[3] == "p" for k in keys),
                alternateKeys=sum(k[3] == "u" for k in keys), foreignKeys=sum(k[3] == "f" for k in keys),
                indexes=len(indexes), uniqueIndexes=sum(i[4] for i in indexes),
                partialIndexes=sum(i[7] is not None for i in indexes), ginIndexes=sum(i[3] == "gin" for i in indexes),
                defaults=sum(c[8] is not None and not c[7] for c in cols),
                identityColumns=sum(c[6] == "d" for c in cols), storedGeneratedColumns=sum(c[7] == "s" for c in cols))


def _advance(order, step):
    """Track only visible names, independently of table definitions and hashes."""
    for e in step["up"]:
        kind = e["kind"]
        if kind == "table":
            if e["after"] is None:
                del order[e["table"]]
            else:
                order[e["table"]] = list(e["columnOrder"])
        elif kind == "column":
            if e["before"] is None:
                order[e["table"]].append(e["name"])
            elif e["after"] is None:
                order[e["table"]].remove(e["name"])
        elif kind == "renameColumn":
            cols = order[e["table"]]
            cols[cols.index(e["name"])] = e["newName"]


class ShapeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.owners = _document("transitions", "4cebfb1810834f4d619d68d7d6ac208babd9a59cdf566cc20f42773bf6809648")["owners"]
        cls.fresh = _document("history", "564d2a28ccfef886be3c56647bedcbc6c214fa665202876ec215d742c975805a")["fresh"]

    def test_all_boundaries_against_both_inventories(self):
        seen, complete, final_rows = 0, {}, []
        for name, owner in self.owners.items():
            steps = [owner["transitions"][identifier] for identifier in owner["ids"]]
            order = {}
            for prefix in range(len(steps) + 1):
                with self.subTest(owner=name, prefix=prefix):
                    if prefix:
                        _advance(order, steps[prefix - 1])
                    tables = shape.state(owner, prefix)
                    raw = json.dumps(tables, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode()
                    sql = shape.render(owner, prefix)
                    self.assertEqual(sql, shape.render_observed(owner, prefix, tables))
                    self.assertEqual(sql, shape.render_variants(owner, prefix, [tables]))
                    rows = _facts(sql)
                    summary = {"sha256": hashlib.sha256(raw).hexdigest(), "counts": _counts(rows)}
                    if prefix:
                        self.assertEqual(summary, steps[prefix - 1]["after"])
                    if prefix < len(steps):
                        self.assertEqual(summary, steps[prefix]["before"])
                    self.assertEqual({k: list(v["columns"]) for k, v in tables.items()}, order)
                    for rel, columns in order.items():
                        observed = [(r[2], r[3]) for r in rows if r[:2] == ["c", rel.split(".")[1]]]
                        self.assertEqual(observed, list(enumerate(columns, 1)))
                    seen += 1
            complete.update(tables)
            final_rows += rows
        self.assertEqual((len(self.owners), seen), (13, 72))
        self.assertEqual(complete, self.fresh["tables"])
        self.assertEqual(_counts(final_rows), self.fresh["totals"])

    def test_owner_scope_determinism_and_read_only_sql(self):
        for name, owner in self.owners.items():
            # Reordering JSON object keys must never reorder visible columns.
            reordered = json.loads(json.dumps(owner, sort_keys=True))
            local = sorted({e["table"].split(".")[1] for step in owner["transitions"].values()
                            for e in step["up"] if e["kind"] == "table"})
            for prefix in range(len(owner["ids"]) + 1):
                with self.subTest(owner=name, prefix=prefix):
                    sql = shape.render(owner, prefix)
                    self.assertEqual(sql, shape.render(reordered, prefix))
                    self.assertTrue(sql.startswith("DO $gs_shape$\n") and sql.endswith("$gs_shape$;\n"))
                    self.assertEqual(sql.count("$gs_shape$"), 2)
                    self.assertEqual(sql.count("EXCEPT ALL"), 2 if prefix else 0)
                    self.assertIn("n.nspname = '" + owner["schema"] + "'", sql)
                    self.assertIn("ARRAY[" + ",".join(map(repr, local)) + "]::pg_catalog.name[]", sql)
                    self.assertNotIn("$EF$", sql)
                    self.assertNotIn("__EFMigrationsHistory", sql)
                    self.assertNotRegex(sql, r"(?i)\b(create|alter|drop|set|insert|update|delete|truncate|"
                                             r"execute|commit|rollback|nextval|setval|transaction)\b")
                    refs = re.findall(r"\b(?:FROM|JOIN) ([\w.]+)", sql)
                    self.assertTrue(all(x.startswith("pg_catalog.") or x in {"managed", "expected", "actual"}
                                        for x in refs))

    def test_retired_and_future_objects(self):
        owner = self.owners["IdentityDbContext"]
        for prefix in (0, 7, 8, 11):
            sql = shape.render(owner, prefix)
            self.assertNotIn("framework.", sql)
            for table in ("InboxMessages", "OutboxMessages"):
                self.assertIn("'" + table + "'", sql)
                self.assertEqual(["t", table, True] in _facts(sql), prefix == 7)
        audit = self.owners["AuditDbContext"]
        self.assertNotIn(["e", "pg_trgm"], _facts(shape.render(audit, 2)))
        self.assertIn(["e", "pg_trgm"], _facts(shape.render(audit, 3)))

    def test_boolean_index_expressions_match_pg_get_expr(self):
        for context, prefix, table, index, expected in [
            ("Tickets", 4, "SlaPolicies", "IX_SlaPolicies_TenantId_Category_Priority", '"Current"'),
            ("Workflows", 1, "Definitions", "IX_Definitions_TenantId_FamilyId", '"Active"'),
            ("Catalog", 5, "ProductImages", "IX_ProductImages_ProductId_Thumbnail", '("IsThumbnail" = true)'),
            ("Chat", 5, "Messages", "IX_Messages_ChannelId_IsPinned", '("IsPinned" = true)'),
        ]:
            with self.subTest(index=index):
                owner = self.owners[context + "DbContext"]
                rows = _facts(shape.render(owner, prefix))
                self.assertEqual([expected], [r[7] for r in rows if r[:3] == ["i", table, index]])

    def test_catalog_guards_and_special_cases(self):
        sql = "".join(shape.render(o, len(o["ids"])) for o in self.owners.values())
        for guard in ("relrowsecurity", "relforcerowsecurity", "relhasrules", "tgisinternal",
                      "attisdropped", "attidentity", "attgenerated", "attcollation", "pg_get_expr",
                      "pg_sequence", "convalidated", "conenforced", "confmatchtype", "confupdtype", "confdeltype",
                      "indisready", "indisvalid", "indislive", "indnullsnotdistinct", "indoption", "indnkeyatts",
                      "indcollation", "indclass", "indexprs", "pg_opclass", "pg_depend", "extnamespace"):
            self.assertIn(guard, sql)
        rows = [r for o in self.owners.values() for r in _facts(shape.render(o, len(o["ids"])))]
        filters = [r[7] for r in rows if r[0] == "i" and r[7]]
        self.assertIn('("Purpose" <> 2)', filters)
        self.assertIn('(("Slug" IS NOT NULL) AND ("IsDeleted" = false))', filters)
        self.assertTrue(any("!~~ 'public/%'::text" in f and "!~~ 'private/%'::text" in f for f in filters))
        self.assertTrue(any(r[0] == "i" and ["OccurredAtUtc", 3, "default"] in r[6] for r in rows))
        self.assertEqual({r[8] for r in rows if r[0] == "c" and r[8] and not r[7]},
                         {"CURRENT_TIMESTAMP", "false", "0", "''::text", "'{}'::jsonb"})
        self.assertEqual([r[8] for r in rows if r[0] == "c" and r[7]],
                         ["""to_tsvector('english'::regconfig, COALESCE("Body", ''::text))"""])
        self.assertEqual(sum(r[0] == "i" for r in rows), 118 + 58 + 4)

    def test_all_reverse_differences_are_explicit_complete_candidates(self):
        seen = set()
        for name, owner in self.owners.items():
            for prefix, identifier in enumerate(owner["ids"]):
                step = owner["transitions"][identifier]
                if not (step["reverseDifferences"] or step["reverseColumnOrderDifferences"]):
                    continue
                seen.add(name)
                other = shape.state(owner, prefix)
                for e in step["down"]:
                    if e.get("table") not in step["reverseColumnOrderDifferences"]:
                        continue
                    table = other[e["table"]]
                    cols = table["columns"]
                    if e["kind"] == "table":
                        table["columns"] = {key: cols[key] for key in e["columnOrder"]}
                    if e["kind"] == "column" and e["before"] is None:
                        cols[e["name"]] = cols.pop(e["name"])
                for diff in step["reverseDifferences"]:
                    rel, key, col, attr = diff["path"]
                    other[rel][key][col][attr] = diff["reverse"]

                standard = shape.render(owner, prefix)
                exact = shape.render_observed(owner, prefix, other)
                self.assertNotEqual(exact, standard)
                combined = shape.render_variants(owner, prefix, [other, other])
                self.assertEqual(_facts(combined), [_facts(standard), _facts(exact)])
                self.assertEqual(combined.count("DO $gs_shape$"), 1)
                self.assertEqual(combined.count("EXCEPT ALL"), 2)
                self.assertEqual(combined.count("candidate.facts"), 2)
        self.assertEqual(seen, {"CatalogDbContext", "ChatDbContext", "TenantDbContext", "IdentityDbContext"})

    def test_no_implicit_mixing_of_order_and_default(self):
        owner, prefix = self.owners["ChatDbContext"], 6
        order_only = shape.state(owner, prefix)
        cols = order_only["chat.ChannelMembers"]["columns"]
        cols["IsMuted"] = cols.pop("IsMuted")
        default_only = shape.state(owner, prefix)
        default_only["chat.ChannelMembers"]["columns"]["IsMuted"]["default"] = False
        both = deepcopy(order_only)
        both["chat.ChannelMembers"]["columns"]["IsMuted"]["default"] = False
        combined = shape.render_variants(owner, prefix, [both])
        for unapproved in (order_only, default_only):
            self.assertNotIn(_facts(shape.render_observed(owner, prefix, unapproved)), _facts(combined))
        self.assertEqual(shape.render_variants(owner, prefix, [order_only, default_only]),
                         shape.render_variants(owner, prefix, [default_only, order_only, default_only]))

    def test_alternatives_cannot_expand_scope_or_weaken_other_guards(self):
        owner, prefix = self.owners["AuditDbContext"], 3
        for case in ("table", "column", "index", "type", "nullable", "expression"):
            with self.subTest(case=case):
                tables = shape.state(owner, prefix)
                table = tables["audit.AuditRecords"]
                if case == "table":
                    tables["framework.OutboxMessages"] = table
                elif case == "column":
                    del table["columns"]["SpanId"]
                elif case == "index":
                    table["indexes"].clear()
                elif case == "type":
                    table["columns"]["SpanId"]["type"] = "integer"
                elif case == "nullable":
                    table["columns"]["SpanId"]["nullable"] = False
                else:
                    table["columns"]["SpanId"]["default"] = "$gs_shape$"
                with self.assertRaises(ValueError):
                    shape.render_observed(owner, prefix, tables)
                with self.assertRaises(ValueError):
                    shape.render_variants(owner, prefix, [tables])

    def test_returned_state_is_detached(self):
        original = deepcopy(self.owners["AuditDbContext"])
        snapshot = shape.state(original, 3)
        snapshot["audit.AuditRecords"]["columns"].clear()
        self.assertEqual(original, self.owners["AuditDbContext"])
        self.assertNotEqual(snapshot, shape.state(original, 3))

    def test_bad_prefix_or_broken_chain(self):
        owner = deepcopy(self.owners["AuditDbContext"])
        for prefix in (-1, 4, None, False, True, 1.0, "1"):
            for fn in (shape.state, shape.render):
                with self.assertRaises(ValueError):
                    fn(owner, prefix)
        owner["transitions"][owner["ids"][1]]["previous"] = None
        with self.assertRaises(ValueError):
            shape.render(owner, 2)

    def test_bad_declarations_are_rejected(self):
        for case in ("schema", "name", "type", "default", "method", "order", "kind", "cross", "before"):
            with self.subTest(case=case):
                owner = deepcopy(self.owners["AuditDbContext"])
                changes = owner["transitions"][owner["ids"][0]]["up"]
                table, index = changes[1], changes[2]
                poison = "x'$gs_shape$; SELECT 1"
                if case == "schema":
                    owner["schema"] = poison
                elif case == "name":
                    index["name"] = poison
                elif case in ("type", "default"):
                    table["after"]["columns"]["Id"][case] = poison
                elif case == "method":
                    index["after"]["method"] = poison
                elif case == "order":
                    table["columnOrder"].pop()
                elif case == "kind":
                    index["kind"] = "unknown"
                elif case == "cross":
                    table["table"] = "framework.Other"
                else:
                    index["before"] = {"columns": ["Id"]}
                with self.assertRaises(ValueError):
                    shape.render(owner, 1)


if __name__ == "__main__":
    unittest.main()
