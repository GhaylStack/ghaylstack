"""Offline declaration, generated SQL and independent value checks. No database."""

import copy
from decimal import Decimal
import hashlib
import itertools
import json
import os
from pathlib import Path
import re
import unittest

from transfers import render


def _read(name, expected):
    root = os.environ.get("GS_TRANSFER_SPECS")
    folder = Path(root) if root else Path(__file__).resolve().parent / "contracts"
    raw = (folder / name).read_bytes()
    if hashlib.sha256(raw).hexdigest() != expected:
        raise ValueError(f"Unreviewed declaration file {name}")
    return json.loads(raw)


TRANSITIONS = _read("postgres-transitions.json", "4cebfb1810834f4d619d68d7d6ac208babd9a59cdf566cc20f42773bf6809648")
HISTORY = _read("postgres-history.json", "564d2a28ccfef886be3c56647bedcbc6c214fa665202876ec215d742c975805a")
STEPS = {
    (owner, name, direction, i): effect
    for owner, context in TRANSITIONS["owners"].items()
    for name, step in context["transitions"].items()
    for direction in ("up", "down")
    for i, effect in enumerate(step[direction]) if effect["kind"] == "data"
}
EFFECTS = {step["table"]: step for step in STEPS.values()}
SQL = {table: render(step) for table, step in EFFECTS.items()}


def _ref(name):
    return ".".join(f'"{part}"' for part in name.split("."))


def _transition(owner, prefix):
    items = TRANSITIONS["owners"][owner + "DbContext"]["transitions"]
    selected, = (v for k, v in items.items() if k.startswith(prefix))
    return selected


def _positions(sql, *tokens):
    pos = -1
    for token in tokens:
        pos = sql.index(token, pos + 1)


class Declarations(unittest.TestCase):
    def test_complete_inventory_and_order(self):
        self.assertEqual(8, len(STEPS))
        self.assertEqual(8, len(SQL))
        self.assertEqual(
            {("Billing", "20260701063312", "up", i) for i in (3, 4, 5)}
            | {("Catalog", "20260512142004", "up", 2),
               ("Catalog", "20260512142004", "down", 1),
               ("Identity", "20260807063015", "up", 0),
               ("Identity", "20260807063015", "up", 1),
               ("Identity", "20261103170127", "up", 0)},
            {(owner.removesuffix("DbContext"), name[:14], d, i) for owner, name, d, i in STEPS},
        )
        for owner, prefix, direction, kinds in (
            ("Catalog", "20260512142004", "up", "table index data column"),
            ("Catalog", "20260512142004", "down", "column data table"),
            ("Identity", "20260807063015", "up", "data data table table"),
            ("Identity", "20261103170127", "up", "data index index"),
            ("Billing", "20260701063312", "up", "column column column data data data column column"),
        ):
            effects = _transition(owner, prefix)[direction]
            self.assertEqual(kinds.split(), [e["kind"] for e in effects])
        self.assertEqual("IsMuted", _transition("Chat", "20260612201021")["up"][0]["name"])

    def test_deterministic_independent_of_input_order(self):
        for effect in STEPS.values():
            snapshot = copy.deepcopy(effect)
            sql = render(effect)
            self.assertEqual(sql, render(dict(reversed(list(effect.items())))))
            self.assertEqual(sql, render(json.loads(json.dumps(effect, sort_keys=True))))
            self.assertEqual(snapshot, effect)

    def test_reject_partial_modified_and_unknown(self):
        for value in (None, [], {}, {"kind": "table"}, {"kind": "data"}):
            with self.assertRaises(ValueError):
                render(value)
        for effect in STEPS.values():
            for field in effect:
                short = effect.copy()
                del short[field]
                for invalid in (short, {**effect, field: "changed"}, {**effect, field: None}):
                    if invalid != effect:
                        with self.assertRaises(ValueError):
                            render(invalid)
            with self.assertRaises(ValueError):
                render({**effect, "unknown": '"$gs_transfer$;'})
            with self.assertRaises(ValueError):
                render({**effect, "requirement": float("nan")})

    def test_single_guarded_command(self):
        for table, sql in SQL.items():
            with self.subTest(table=table):
                self.assertTrue(sql.startswith("DO $gs_transfer$\n"))
                self.assertTrue(sql.endswith("\nEND;\n$gs_transfer$;"))
                self.assertEqual(2, sql.count("$gs_transfer$"))
                self.assertNotIn("$EF$", sql)
                self.assertIn(_ref(table), sql)
                self.assertIn("IN SHARE ROW EXCLUSIVE MODE NOWAIT;", sql)
                _positions(sql, "transaction_isolation", "LOCK TABLE", "relrowsecurity",
                           "pg_catalog.pg_trigger", "ix.indisprimary", "pg_catalog.unnest")
                code = re.sub(r"'(?:''|[^'])*'" r'|"(?:[^"]|"")*"', "", sql)
                self.assertNotIn("'", code)
                self.assertNotIn('"', code)
                self.assertNotRegex(code, r"(?i)\b(?:COMMIT|ROLLBACK|GRANT|REVOKE|CREATE|DROP|ALTER|"
                                          r"TRUNCATE|SET\s+(?:ROLE|SESSION)|EXECUTE|nextval|setval)\b")
                self.assertEqual(len(re.findall(r"(?m)^\s*IF ", code)), code.count("END IF;"))
                level = 0
                for token in re.findall("[()]", code):
                    level += 1 if token == "(" else -1
                    self.assertGreaterEqual(level, 0)
                self.assertEqual(0, level)
                for action in ("INSERT INTO ", "UPDATE ", "DELETE FROM "):
                    if action in sql:
                        _positions(sql, "NOWAIT;", "RAISE EXCEPTION", action, "RAISE EXCEPTION")
                        self.assertNotIn(action + _ref(HISTORY["history"]["table"]["defaultQualifiedName"]), sql)


def _backfill(rows, parents, wallet):
    results = []
    for row in rows:
        parent, = [p for p in parents if p["Id"] == row["ref"]]
        value = parent["Currency"]
        owner = parent["TenantId"]
        if not owner or not owner.strip() or (wallet and owner != row["TenantId"]):
            raise ValueError("owner")
        if not value or not value.strip() or len(value) > 8 or row["target"] not in (None, value):
            raise ValueError("currency")
        results.append({**row, "target": value})
    return results


def _annual(amount, currency, existing):
    if amount is not None and (not currency or not currency.strip() or len(currency) > 8):
        raise ValueError("currency")
    result = None if amount is None else currency
    if existing is not None and existing != result:
        raise ValueError("annual")
    return result


class Billing(unittest.TestCase):
    def test_amount_and_scope_guards(self):
        for table in ("billing.WalletTransactions", "billing.InvoiceLineItems"):
            sql, e = SQL[table], EFFECTS[table]
            matching = f'c."{e["localKey"]}" = p."{e["sourceKey"]}"'
            self.assertEqual(3, sql.count(matching))
            self.assertEqual(3 if table.endswith("WalletTransactions") else 0,
                             sql.count('c."TenantId" COLLATE pg_catalog."C"'))
            _positions(sql, "LEFT JOIN " + _ref(e["sourceTable"]), 'p."Id" IS NULL',
                       'pg_catalog.length(p."Currency") > 8', "IS DISTINCT FROM",
                       "UPDATE " + _ref(table), f'SET "{e["name"]}" = p."Currency"',
                       f'c."{e["name"]}" IS NULL;', "LEFT JOIN", "IS DISTINCT FROM")
            self.assertNotIn('"Amount"', sql)

    def test_children_preserve_precision_and_refuse_ambiguity(self):
        child = dict(ref=1, TenantId="A", target=None, Amount=Decimal("-12345678901234.5678"))
        parent = dict(Id=1, TenantId="A", Currency="OMR")
        for wallet in (False, True):
            for target in (None, "OMR"):
                row, = _backfill([{**child, "target": target}], [parent], wallet)
                self.assertEqual(row, {**child, "target": "OMR"})
                self.assertEqual(row["Amount"].as_tuple(), child["Amount"].as_tuple())
            for parents in ([], [parent, parent], [{**parent, "Id": 2}],
                            [{**parent, "TenantId": ""}], [{**parent, "TenantId": "\t"}]):
                with self.assertRaises(ValueError):
                    _backfill([child], parents, wallet)
            for currency in (None, "", "  ", "123456789"):
                with self.assertRaises(ValueError):
                    _backfill([child], [{**parent, "Currency": currency}], wallet)
            for conflict in ("EUR", "omr", "OMR "):
                with self.assertRaises(ValueError):
                    _backfill([{**child, "target": conflict}], [parent], wallet)
        for tenant in ("a", "B", "A ", None):
            with self.assertRaises(ValueError):
                _backfill([{**child, "TenantId": tenant}], [parent], True)
        self.assertEqual([], _backfill([], [], True))

    def test_annual_zero_optional_absent_and_conflicts(self):
        sql = SQL["billing.Plans"]
        _positions(sql, '"AnnualPrice" IS NULL AND "AnnualPriceCurrency" IS NOT NULL',
                   'UPDATE "billing"."Plans"', 'SET "AnnualPriceCurrency" = "Currency"',
                   'WHERE "AnnualPrice" IS NOT NULL AND "AnnualPriceCurrency" IS NULL;',
                   "IS DISTINCT FROM")
        for amount, existing in itertools.product((None, 0, Decimal("0.0001")), (None, "OMR", "EUR")):
            if existing and (amount is None or existing != "OMR"):
                with self.assertRaises(ValueError):
                    _annual(amount, "OMR", existing)
            else:
                self.assertEqual(None if amount is None else "OMR", _annual(amount, "OMR", existing))
        for bad in (None, "", "  ", "123456789"):
            with self.assertRaises(ValueError):
                _annual(0, bad, None)


def _images(products):
    children = []
    for key, url, created, modified, deleted in products:
        if url is None:
            continue
        if not url.strip(" ") or len(url) > 512:
            raise ValueError("archive")
        children.append(dict(Id=len(children) + 1, ProductId=key, Url=url, FileAssetId=None,
                             IsThumbnail=True, SortOrder=0,
                             CreatedAtUtc=created if modified is None else modified))
    return children


class Images(unittest.TestCase):
    def test_prefix_columns_only_and_preservation(self):
        sql = SQL["catalog.ProductImages"]
        self.assertNotIn('"TenantId"', sql)
        self.assertNotIn('"IsDeleted"', sql)
        _positions(sql, 'SELECT 1 FROM "catalog"."ProductImages"',
                   """pg_catalog.btrim(p."ImageUrl", ' ')) = 0""",
                   'INSERT INTO "catalog"."ProductImages"',
                   'SELECT pg_catalog.gen_random_uuid(), p."Id", NULL, p."ImageUrl", TRUE, 0,',
                   'COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc")',
                   """pg_catalog.btrim(p."ImageUrl", ' ')) > 0""",
                   "FULL JOIN", 'img."CreatedAtUtc" IS DISTINCT FROM original.stamp',
                   'img."Url" COLLATE pg_catalog."C" IS DISTINCT FROM',
                   'GROUP BY "ProductId" HAVING pg_catalog.count(*) > 1')
        self.assertEqual(1, sql.count("gen_random_uuid()"))
        for name in EFFECTS["catalog.ProductImages"]["mapping"]:
            self.assertIn(f'img."{name}"', sql)

    def test_spaces_tabs_padding_and_soft_delete(self):
        urls = [None, "\t", "  x  ", "\u00A0", "ب" * 512, "x"]
        rows = [(i, url, 1, None if i % 2 else 0, True) for i, url in enumerate(urls)]
        images = _images(rows)
        self.assertEqual(urls[1:], [item["Url"] for item in images])
        self.assertEqual([1, 0, 1, 0, 1], [item["CreatedAtUtc"] for item in images])
        self.assertEqual(len(images), len({item["Id"] for item in images}))
        for url in ("", " ", "   ", "x" * 513):
            with self.assertRaises(ValueError):
                _images(rows + [(20, url, 1, 2, False)])

    def test_reverse_inspection_only_for_populated_images(self):
        sql = SQL["catalog.Products"]
        _positions(sql, '"ImageUrl" IS NOT NULL', 'IF NOT EXISTS (SELECT 1 FROM "catalog"."ProductImages"',
                   "THEN RETURN", "LEFT JOIN", "pg_catalog.count(*) <> 1",
                   'pg_catalog.max(img."Url")', 'FILTER (WHERE img."IsThumbnail" IS TRUE)) > 512',
                   "cannot retain image identity")
        self.assertNotRegex(sql, r"\b(?:DELETE|UPDATE|INSERT)\b")
        self.assertNotIn('max(img."Url" COLLATE', sql)


OUTBOX = "framework.OutboxMessages"
INBOX = "framework.InboxMessages"


def _dependencies(eventing, lease, outbox, inbox, sending, receiving):
    if not any((eventing, lease, outbox, inbox, sending, receiving)):
        return "empty"
    if not (eventing and outbox and inbox):
        raise ValueError("partial")
    return "transfer" if sending or receiving else "empty"


def _merge(spec, sources, destinations, leased=False):
    def key(row):
        return tuple(row[name] for name in spec["key"])

    result = {key(row): row.copy() for row in destinations}
    if len(result) != len(destinations) or len({key(row) for row in sources}) != len(sources):
        raise ValueError("ambiguous")
    for message in sources:
        identity = key(message)
        if identity in result:
            if any(result[identity][name] != message[name] for name in spec["columns"]):
                raise ValueError("collision")
        else:
            result[identity] = {name: message[name] for name in spec["columns"]}
            if leased:
                result[identity].update(ClaimedBy=None, ClaimedUntilUtc=None)
    return list(result.values())


class Messages(unittest.TestCase):
    def test_dependency_truth_table(self):
        # Both sources must be empty for the no-Eventing exception.
        for state in itertools.product((False, True), repeat=6):
            eventing, lease, outbox, inbox, sending, receiving = state
            if not any(state):
                self.assertEqual("empty", _dependencies(*state))
            elif (eventing, outbox, inbox) == (True, True, True):
                self.assertEqual("transfer" if sending or receiving else "empty", _dependencies(*state))
            else:
                with self.assertRaises(ValueError):
                    _dependencies(*state)
        for table in (OUTBOX, INBOX):
            sql = SQL[table]
            history = HISTORY["history"]["table"]["defaultQualifiedName"]
            _positions(sql, "LOCK TABLE " + _ref(history), "FROM " + _ref(history),
                       EFFECTS[table]["requiresId"], "20260807073222_OutboxClaimLease",
                       'NOT EXISTS (SELECT 1 FROM "identity"."OutboxMessages")',
                       'AND NOT EXISTS (SELECT 1 FROM "identity"."InboxMessages")',
                       "NOT has_eventing AND NOT has_lease AND NOT outbox_present AND NOT inbox_present",
                       "AND sources_empty THEN", "RETURN;",
                       "IF NOT has_eventing OR NOT outbox_present OR NOT inbox_present", "RAISE EXCEPTION",
                       'LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages"',
                       "FULL JOIN actual", "a.attrelid IS NULL", "IX_OutboxMessages_Pending",
                       "IF sources_empty THEN RETURN", "INSERT INTO")
            self.assertNotIn("ProductVersion", sql)
            self.assertNotRegex(sql, r"\b(?:UPDATE|DELETE|ON CONFLICT)\b")

    def test_actual_store_shapes_and_lease_prefix(self):
        create = _transition("Eventing", "20260807062955")["up"]
        lease = _transition("Eventing", "20260807073222")["up"]
        retired = _transition("Identity", "20260807063015")["up"]
        for table in (OUTBOX, INBOX):
            sql = SQL[table]
            descriptor = EFFECTS[table]
            target, = (e["after"] for e in create if e.get("table") == table)
            source, = (e["before"] for e in retired if e["table"] == descriptor["sourceTable"])
            self.assertEqual(target["columns"], source["columns"])
            self.assertEqual(set(target["columns"]), set(descriptor["columns"]))
            self.assertEqual(descriptor["key"], next(iter(target["primaryKey"].values())))
            self.assertIn("ARRAY[" + ", ".join(map(repr, descriptor["key"])) + "]", sql)
            for name, column in target["columns"].items():
                required = str(not column["nullable"]).upper()
                self.assertIn(f"('{name}', '{column['type']}', {required}, FALSE)", sql)
            for effect in lease[:2]:
                self.assertIn(f"('{effect['name']}', '{effect['after']['type']}', FALSE, TRUE)", sql)
            self.assertIn("ARRAY" + str(lease[2]["after"]["columns"]), sql)
            self.assertIn("a.atthasdef", sql)
            self.assertIn("a.attidentity <> ''", sql)

    def test_insert_projection_and_full_coverage_before_retirement(self):
        for table in (OUTBOX, INBOX):
            sql = SQL[table]
            spec = EFFECTS[table]
            columns = ", ".join(f'"{field}"' for field in spec["columns"])
            projection = ", ".join(f'src."{field}"' for field in spec["columns"])
            key = " AND ".join(f'src."{field}" = dst."{field}"' for field in spec["key"])
            self.assertEqual(1, sql.count("INSERT INTO"))
            _positions(sql, f"JOIN {_ref(table)} AS dst ON {key}", f"INSERT INTO {_ref(table)} ({columns})",
                       f"SELECT {projection}", f'FROM {_ref(spec["sourceTable"])} AS src',
                       "WHERE NOT EXISTS", f"FROM {_ref(table)} AS dst WHERE {key}",
                       f"LEFT JOIN {_ref(table)} AS dst ON {key}", 'dst."Id" IS NULL')
            for part in sql.split("INSERT INTO"):
                for name in spec["columns"]:
                    self.assertRegex(part, rf'src\."{name}"(?: COLLATE pg_catalog\."C")? '
                                           rf'IS DISTINCT FROM dst\."{name}"')
            self.assertNotIn("ClaimedBy", sql.split("INSERT INTO")[1])
            self.assertNotIn("ClaimedUntilUtc", sql.split("INSERT INTO")[1])
        self.assertIn('JOIN "framework"."InboxMessages" AS dst', SQL[OUTBOX].split("INSERT INTO")[0])
        self.assertIn('LEFT JOIN "framework"."OutboxMessages" AS dst', SQL[INBOX].split("INSERT INTO")[1])

    def test_merge_retries_collisions_and_duplicate_handlers(self):
        outbox = dict(Id=1, CreatedOnUtc=2, Type="event", Payload='{"k":1}', TenantId="synthetic",
                      CorrelationId=None, ProcessedOnUtc=None, RetryCount=4, LastError="delayed",
                      IsDead=False, NextRetryAt=9)
        inbox = dict(Id=1, EventType="event", HandlerName="handler-a", ProcessedOnUtc=2, TenantId=None)
        for table, source in ((OUTBOX, outbox), (INBOX, inbox)):
            spec = EFFECTS[table]
            self.assertEqual(set(spec["columns"]), set(source))
            existing = source.copy()
            if table == OUTBOX:
                existing.update(ClaimedBy="worker", ClaimedUntilUtc=10)
            self.assertEqual([existing], _merge(spec, [source], [existing]))
            self.assertEqual([], _merge(spec, [], []))
            for field in set(spec["columns"]) - set(spec["key"]):
                other = {**existing, field: None if existing[field] is not None else "present"}
                with self.subTest(table=table, field=field), self.assertRaises(ValueError):
                    _merge(spec, [source], [other])
            for a, b in (([source, source], []), ([], [existing, existing])):
                with self.assertRaises(ValueError):
                    _merge(spec, a, b)
        new_message = {**outbox, "Id": 2, "TenantId": None, "IsDead": True}
        rows = _merge(EFFECTS[OUTBOX], [new_message], [outbox], leased=True)
        self.assertEqual({**new_message, "ClaimedBy": None, "ClaimedUntilUtc": None}, rows[1])
        self.assertEqual(rows, _merge(EFFECTS[OUTBOX], [new_message], rows, leased=True))
        other_handler = {**inbox, "HandlerName": "handler-b"}
        self.assertEqual([inbox, other_handler], _merge(EFFECTS[INBOX], [other_handler], [inbox]))


CLAIMS = "identity.RoleClaims"


def _consolidate(rows, roles, normalize=lambda s: s):
    all_groups, retained = {}, []
    for row in rows:
        key = tuple(row[k] for k in ("RoleId", "ClaimType", "ClaimValue"))
        if None in key:
            retained.append(row)
        else:
            all_groups.setdefault(tuple(map(normalize, key)), []).append(row)
    for group in all_groups.values():
        kept = min(group, key=lambda row: row["Id"])
        if len(group) > 1:
            for row in group:
                tenant = row["TenantId"]
                if not tenant or not tenant.strip() or roles.get(row["RoleId"]) != tenant:
                    raise ValueError("owner")
                if {**row, "Id": kept["Id"]} != kept:
                    raise ValueError("metadata")
        retained.append(kept)
    return sorted(retained, key=lambda row: row["Id"])


class Claims(unittest.TestCase):
    sample = dict(Id=10, RoleId="role", ClaimType="read", ClaimValue="resource",
                  TenantId="tenant", CreatedOn=1, CreatedBy=None)
    roles = {"role": "tenant"}

    def test_all_non_id_columns_compared_and_sequence_untouched(self):
        sql = SQL[CLAIMS]
        fields = set(re.findall(r'IS DISTINCT FROM kept\."(\w+)"', sql))
        self.assertEqual(set(self.sample) - {"Id"}, fields)
        _positions(sql, 'LOCK TABLE "identity"."RoleClaims", "identity"."Roles"',
                   'pg_catalog.min("Id") AS survivor', 'GROUP BY "RoleId", "ClaimType", "ClaimValue"',
                   'LEFT JOIN "identity"."Roles" AS owner', 'owner."Id" IS NULL',
                   'owner."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM',
                   "non-identical metadata", 'DELETE FROM "identity"."RoleClaims"',
                   'c."Id" > g.survivor', "Role claim duplicate remains")
        predicate = " AND ".join(f'"{name}" IS NOT NULL' for name in EFFECTS[CLAIMS]["key"])
        self.assertEqual(4, sql.count(predicate))
        self.assertNotIn("UPDATE ", sql)
        self.assertNotIn("INSERT ", sql)
        self.assertEqual(1, sql.count("DELETE FROM "))

    def test_foreign_keys_are_checked_under_lock_before_claim_consolidation(self):
        _positions(SQL[CLAIMS], 'LOCK TABLE "identity"."RoleClaims"', "ref.contype = 'f'",
                   """ref.confrelid = '"identity"."RoleClaims"'::pg_catalog.regclass""",
                   "inbound references", 'DELETE FROM "identity"."RoleClaims"')

    def test_lowest_identifier_for_every_order_and_all_null_patterns(self):
        group = [{**self.sample, "Id": i} for i in (10, -2, 7)]
        for permutation in itertools.permutations(group):
            self.assertEqual([group[1]], _consolidate(permutation, self.roles))
        for mask in itertools.product((False, True), repeat=3):
            if not any(mask):
                continue
            nulls = {k: None for k, missing in zip(EFFECTS[CLAIMS]["key"], mask) if missing}
            untouched = [{**self.sample, **nulls, "Id": i, "CreatedOn": i} for i in (20, 21)]
            self.assertEqual([group[1], *untouched], _consolidate(group + untouched, self.roles))
        self.assertEqual([], _consolidate([], {}))

    def test_non_identical_attribution_metadata_and_collation(self):
        for difference in (dict(CreatedBy="author"), dict(CreatedOn=2), dict(TenantId="another"),
                           dict(ClaimType="READ"), dict(ClaimValue="RESOURCE"), dict(RoleId="ROLE"),
                           dict(unknown="extra")):
            with self.subTest(difference=difference), self.assertRaises(ValueError):
                _consolidate([self.sample, {**self.sample, "Id": 2, **difference}],
                             {**self.roles, "ROLE": "tenant"}, str.casefold)
        for tenant, owner in (("tenant", "other"), ("tenant", None), ("", ""), ("  ", "  ")):
            pair = [{**self.sample, "TenantId": tenant, "Id": i} for i in (1, 2)]
            with self.assertRaises(ValueError):
                _consolidate(pair, {"role": owner} if owner else {})


if __name__ == "__main__":
    unittest.main()
