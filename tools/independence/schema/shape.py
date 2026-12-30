"""Owner-local PostgreSQL 18 catalog checks derived from ordered forward effects."""

from copy import deepcopy
import json
import re


def _require(condition):
    if not condition:
        raise ValueError("Unsupported or inconsistent physical declaration")


def _name(value):
    _require(type(value) is str and re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]{0,62}", value))
    return value


def _relation(schema, value):
    _require(type(value) is str and value.startswith(schema + "."))
    return _name(value[len(schema) + 1:])


def _change(tables, e):
    """Replay one local structural change. Data rules and reverse effects stay inert."""
    kind, rel = e["kind"], e["table"]
    old, new = e["before"], deepcopy(e["after"])
    if kind == "table":
        _require(tables.get(rel) == old and (new is None) != (old is None))
        columns, order = (new or old)["columns"], e["columnOrder"]
        _require(len(order) == len(columns) and set(order) == columns.keys())
        if new is None:
            _require(list(tables.pop(rel)["columns"]) == order)
        else:
            new["columns"] = {_name(col): columns[col] for col in order}
            tables[rel] = new
        return

    table, name = tables[rel], _name(e["name"])
    if kind == "foreignKey":
        keys = {fk["name"]: fk for fk in table.get("foreignKeys", [])}
        field = "foreignKeys"
    else:
        field = {"column": "columns", "renameColumn": "columns", "index": "indexes"}[kind]
        keys = table.setdefault(field, {})
    _require(keys.get(name) == old)
    if kind == "renameColumn":
        target = _name(e["newName"])
        _require(target not in keys and old == new)
        table[field] = {target if k == name else k: v for k, v in keys.items()}
        return
    if new is None:
        del keys[name]
    else:
        keys[name] = new
    if not keys:
        table.pop(field, None)
    elif kind == "foreignKey":
        _require(all(k == v["name"] for k, v in keys.items()))
        table[field] = [keys[k] for k in sorted(keys)]


def _replay(owner, prefix):
    schema = _name(owner["schema"])
    ids, transitions = owner["ids"], owner["transitions"]
    _require(type(prefix) is int and 0 <= prefix <= len(ids))
    _require(len(set(ids)) == len(ids) and set(ids) == transitions.keys())
    known, tables, trgm = set(), {}, False
    for i, identifier in enumerate(ids):
        step = transitions[identifier]
        _require(step["previous"] == (ids[i - 1] if i else None))
        for e in step["up"]:
            kind = e["kind"]
            if kind == "data":
                _require(e["rule"] in {"parentCurrency", "annualCurrency", "legacyImageToThumbnail",
                                       "transferMessages", "deduplicateRoleClaims"})
                continue
            if kind in {"schema", "extension"}:
                _require(e["name"] == (schema if kind == "schema" else "pg_trgm"))
                _require(e["before"] is None and e["after"] == {"present": True})
                trgm |= kind == "extension" and i < prefix
                continue
            _require(kind in {"table", "column", "renameColumn", "foreignKey", "index"})
            local = _relation(schema, e["table"])
            if kind == "table":
                known.add(local)  # Includes future creations and retired names, even at zero.
            if i < prefix:
                _change(tables, e)
    return schema, sorted(known), tables, trgm


_TYPES = {
    "uuid", "integer", "smallint", "bigint", "text", "boolean", "numeric(18,4)",
    "double precision", "timestamp with time zone", "jsonb", "tsvector",
}


def _expression(c, columns):
    """Expected pg_get_expr output for the supported column declarations."""
    typ = c["type"]
    _require(type(c["nullable"]) is bool)
    _require(typ in _TYPES or re.fullmatch(r"character varying\([1-9][0-9]{0,6}\)", typ))
    extra = c.keys() - {"type", "nullable"}
    if not extra:
        return None
    if extra == {"identity"}:
        _require(typ == "integer" and not c["nullable"] and c["identity"] == "by default")
        return None
    if extra == {"generation"}:
        _require(typ == "tsvector" and columns["Body"]["type"] == "text")
        _require(c["generation"] == {"mode": "always stored", "source": "Body",
                                     "configuration": "english", "nullAs": "", "function": "to_tsvector"})
        return """to_tsvector('english'::regconfig, COALESCE("Body", ''::text))"""
    _require(extra == {"default"})
    value = c["default"]
    if typ == "text" and value == "":
        return "''::text"
    if typ == "jsonb" and value == {}:
        return "'{}'::jsonb"
    if typ == "boolean" and value is False:
        return "false"
    if typ == "integer" and type(value) is int and value == 0:
        return "0"
    _require(typ == "timestamp with time zone" and value == {"time": "transaction start"})
    return "CURRENT_TIMESTAMP"


# Expected single-column pg_get_expr forms in the restored PostgreSQL catalog.
_BARE_BOOLEAN = {
    ("tickets", "SlaPolicies", "IX_SlaPolicies_TenantId_Category_Priority"): "Current",
    ("workflows", "Definitions", "IX_Definitions_TenantId_FamilyId"): "Active",
}


def _predicate(terms, columns, bare_field):
    """Compare deparsed predicates as data. Never execute catalog expressions."""
    pieces = []
    for term in terms:
        name, op, *values = term
        col = '"' + _name(name) + '"'
        typ = columns[name]["type"]
        if op == "non-null" and not values:
            expr = f"{col} IS NOT NULL"
        elif op == "excludes prefix":
            _require(values in (["public/"], ["private/"]) and typ.startswith("character varying("))
            expr = f"({col})::text !~~ '{values[0]}%'::text"
        else:
            _require(op in ("=", "!=") and len(values) == 1)
            value = values[0]
            _require((typ == "boolean" and type(value) is bool) or
                     (typ == "integer" and type(value) is int and 0 <= value <= 2))
            if len(terms) == 1 and name == bare_field and op == "=" and value is True:
                return col
            expr = f"{col} {'<>' if op == '!=' else '='} {str(value).lower()}"
        pieces.append(f"({expr})")
    if len(pieces) > 1:
        return "(" + " AND ".join(pieces) + ")"
    return pieces[0] if pieces else None


def _keys(names, columns):
    _require(type(names) is list and names and len(set(names)) == len(names))
    _require(all(_name(key) in columns for key in names))
    return names


def _index(schema, rel, name, ix, columns, primary=False):
    _require(not ix.keys() - {"columns", "unique", "method", "operatorClass", "descending", "allOf"})
    keys = _keys(ix["columns"], columns)
    descending = ix.get("descending", [])
    _require(type(descending) is list and set(descending) <= set(keys))
    method, op = ix.get("method", "btree"), ix.get("operatorClass")
    unique = ix.get("unique", False)
    _require(type(unique) is bool)
    if method == "gin":
        _require(not unique and not descending and len(keys) == 1)
        _require(op == {"jsonb": "jsonb_path_ops", "text": "gin_trgm_ops",
                        "tsvector": "tsvector_ops"}[columns[keys[0]]["type"]])
    else:
        _require(method == "btree" and op is None)
    # PostgreSQL records DESC and default NULLS FIRST in the low two option bits.
    parts = [[key, 3 if key in descending else 0, op or "default"] for key in keys]
    bare_field = _BARE_BOOLEAN.get((schema, rel, name)) if unique else None
    predicate = _predicate(ix.get("allOf", []), columns, bare_field)
    return ["i", rel, _name(name), method, unique, primary, parts, predicate, True]


def _facts(schema, tables, trgm):
    if trgm:
        yield ["e", "pg_trgm"]
    for qualified, table in sorted(tables.items()):
        rel = _relation(schema, qualified)
        _require(not table.keys() - {"columns", "primaryKey", "alternateKeys", "indexes", "foreignKeys"})
        _require(len(table["primaryKey"]) == 1)
        yield ["t", rel, True]
        columns = table["columns"]
        for ordinal, (name, c) in enumerate(columns.items(), 1):
            expr = _expression(c, columns)
            yield ["c", rel, ordinal, _name(name), c["type"], c["nullable"],
                   "d" if "identity" in c else "", "s" if "generation" in c else "", expr, True]
        for kind, field in (("p", "primaryKey"), ("u", "alternateKeys")):
            for name, keys in sorted(table.get(field, {}).items()):
                yield ["k", rel, _name(name), kind, _keys(keys, columns), None, True]
                yield _index(schema, rel, name, {"columns": keys, "unique": True}, columns, kind == "p")
        for fk in sorted(table.get("foreignKeys", []), key=lambda x: x["name"]):
            _require(fk.keys() == {"name", "target", "columns", "targetColumns", "delete"})
            target = _relation(schema, fk["target"])
            refs = _keys(fk["targetColumns"], tables[fk["target"]]["columns"])
            _require(len(refs) == len(fk["columns"]))
            action = {"cascade": "c", "restrict": "r"}[fk["delete"]]
            yield ["k", rel, _name(fk["name"]), "f", _keys(fk["columns"], columns),
                   [schema, target, refs, action], True]
        for name, ix in sorted(table.get("indexes", {}).items()):
            _require(ix.get("operatorClass") != "gin_trgm_ops" or trgm)
            yield _index(schema, rel, name, ix, columns)


def _plan(owner, prefix):
    try:
        schema, known, tables, trgm = _replay(owner, prefix)
        return schema, known, tables, list(_facts(schema, tables, trgm)), trgm
    except (KeyError, TypeError, AttributeError, IndexError) as exc:
        raise ValueError("Invalid physical declaration") from exc


def state(owner: dict, prefix: int) -> dict:
    """Return an independent table map. Iterating each columns map gives visible order."""
    return _plan(owner, prefix)[2]


# Each SELECT supplies one category of comparable facts. The final boolean
# records invariants shared by all declarations in that category.
_ACTUAL = """
    SELECT pg_catalog.jsonb_build_array('t', m.relname,
      m.relkind = 'r' AND m.relpersistence = 'p' AND NOT m.relispartition AND
      NOT m.relrowsecurity AND NOT m.relforcerowsecurity AND NOT m.relhasrules AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_trigger t
                  WHERE t.tgrelid = m.oid AND NOT t.tgisinternal) AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_inherits h
                  WHERE h.inhrelid = m.oid OR h.inhparent = m.oid))
    FROM managed m
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('c', m.relname,
      pg_catalog.row_number() OVER (PARTITION BY m.oid ORDER BY a.attnum),
      a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
      a.attidentity::pg_catalog.text, a.attgenerated::pg_catalog.text,
      pg_catalog.pg_get_expr(d.adbin, d.adrelid),
      t.typnamespace = 'pg_catalog'::pg_catalog.regnamespace AND a.attcollation = t.typcollation
      AND (a.attidentity = '' OR 1 = (
        SELECT pg_catalog.count(*) FROM pg_catalog.pg_depend b
        JOIN pg_catalog.pg_class s ON s.oid = b.objid
        JOIN pg_catalog.pg_sequence q ON q.seqrelid = s.oid
        WHERE b.refobjid = m.oid AND b.refobjsubid = a.attnum AND b.deptype = 'i'
          AND b.classid = 'pg_catalog.pg_class'::pg_catalog.regclass AND b.refclassid = b.classid
          AND s.relkind = 'S' AND s.relnamespace = m.relnamespace AND s.relowner = m.relowner
          AND q.seqtypid = a.atttypid)))
    FROM managed m
    JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid
    JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
    LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = m.oid AND d.adnum = a.attnum
    WHERE a.attnum > 0 AND NOT a.attisdropped
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('k', m.relname, k.conname, k.contype::pg_catalog.text,
      ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.conkey) WITH ORDINALITY AS v(num, pos)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = v.num ORDER BY v.pos),
      CASE WHEN k.contype = 'f' THEN pg_catalog.jsonb_build_array(n.nspname, r.relname,
        ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.confkey) WITH ORDINALITY AS v(num, pos)
              JOIN pg_catalog.pg_attribute a ON a.attrelid = r.oid AND a.attnum = v.num ORDER BY v.pos),
        k.confdeltype::pg_catalog.text) END,
      k.convalidated AND k.conenforced AND NOT k.condeferrable AND NOT k.condeferred AND
      CASE WHEN k.contype = 'f' THEN k.confupdtype = 'a' AND k.confmatchtype = 's'
           ELSE support.relname = k.conname END)
    FROM managed m
    JOIN pg_catalog.pg_constraint k ON k.conrelid = m.oid
    LEFT JOIN pg_catalog.pg_class support ON support.oid = k.conindid
    LEFT JOIN pg_catalog.pg_class r ON r.oid = k.confrelid
    LEFT JOIN pg_catalog.pg_namespace n ON n.oid = r.relnamespace
    WHERE k.contype <> 'n' OR NOT k.conenforced OR NOT k.convalidated
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('i', m.relname, x.relname, am.amname,
      i.indisunique, i.indisprimary,
      ARRAY(SELECT pg_catalog.jsonb_build_array(a.attname, i.indoption[p],
              CASE WHEN i.indcollation[p] <> a.attcollation THEN NULL
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND am.amname = 'btree'
                        AND oc.opcdefault THEN 'default'::pg_catalog.text
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND oc.opcname <> 'gin_trgm_ops'
                        THEN oc.opcname::pg_catalog.text
                   WHEN oc.opcname = 'gin_trgm_ops' AND EXISTS (
                     SELECT FROM pg_catalog.pg_depend d
                     JOIN pg_catalog.pg_extension e ON e.oid = d.refobjid
                     WHERE d.classid = 'pg_catalog.pg_opclass'::pg_catalog.regclass AND d.objid = oc.oid
                       AND d.refclassid = 'pg_catalog.pg_extension'::pg_catalog.regclass
                       AND d.deptype = 'e' AND e.extname = 'pg_trgm' AND e.extnamespace = oc.opcnamespace)
                        THEN oc.opcname::pg_catalog.text END)
            FROM pg_catalog.generate_series(0, i.indnkeyatts - 1) AS g(p)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = i.indkey[p]
            JOIN pg_catalog.pg_opclass oc ON oc.oid = i.indclass[p] ORDER BY p),
      pg_catalog.pg_get_expr(i.indpred, i.indrelid),
      i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND NOT i.indisexclusion
      AND NOT i.indnullsnotdistinct AND i.indnatts = i.indnkeyatts AND i.indexprs IS NULL
      AND x.relkind = 'i' AND x.relnamespace = m.relnamespace)
    FROM managed m
    JOIN pg_catalog.pg_index i ON i.indrelid = m.oid
    JOIN pg_catalog.pg_class x ON x.oid = i.indexrelid
    JOIN pg_catalog.pg_am am ON am.oid = x.relam"""

_EXTENSION = """
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('e', e.extname)
    FROM pg_catalog.pg_extension e WHERE e.extname = 'pg_trgm'"""


def render(owner: dict, prefix: int) -> str:
    """Return one read-only DO statement for a previously resolved history prefix."""
    schema, names, _, facts, trgm = _plan(owner, prefix)
    return _statement(schema, names, facts, trgm)


def _fixed_fields(rows):
    """Column order and ordinary defaults are the only reversible variations here."""
    columns = {(r[1], r[3]): (r[4:8], r[8] if r[7] else None) for r in rows if r[0] == "c"}
    return columns, [r for r in rows if r[0] != "c"]


def _candidate(schema, standard, rules, trgm, tables):
    try:
        _require(tables.keys() == standard.keys())
        for name, table in standard.items():
            _require(tables[name]["columns"].keys() == table["columns"].keys())
        rows = list(_facts(schema, tables, trgm))
        _require(_fixed_fields(rows) == rules)
        return rows
    except (KeyError, TypeError, AttributeError, IndexError) as exc:
        raise ValueError("Invalid alternative physical declaration") from exc


def render_observed(owner: dict, prefix: int, tables: dict) -> str:
    """Expect exactly one trusted table map including its own order and defaults."""
    schema, names, standard, rows, trgm = _plan(owner, prefix)
    candidate = _candidate(schema, standard, _fixed_fields(rows), trgm, tables)
    return _statement(schema, names, candidate, trgm)


def render_variants(owner: dict, prefix: int, variants) -> str:
    """Accept the forward state or any one complete, caller-authorized table map."""
    schema, names, standard, rows, trgm = _plan(owner, prefix)
    rules = _fixed_fields(rows)
    choices = {_payload(_candidate(schema, standard, rules, trgm, v)) for v in variants}
    choices.discard(_payload(rows))
    return _statement(schema, names, rows, trgm, sorted(choices))


def _payload(rows):
    serialized = json.dumps(rows, separators=(",", ":"))
    _require("$" not in serialized)
    return serialized


def _statement(schema, names, facts, trgm, alternatives=()):
    names_sql = ",".join("'" + name + "'" for name in names)
    managed = f"""SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = '{schema}' AND c.relname = ANY(ARRAY[{names_sql}]::pg_catalog.name[])"""
    query = managed
    if alternatives:
        data = "[" + ",".join([_payload(facts), *alternatives]) + "]"
        expected = "$gs_expected$" + data + "$gs_expected$"
        # Quantify over whole candidates outside the symmetric difference. A
        # catalog with the order from one and a default from another must fail.
        query = f"""WITH managed AS (
      {managed}
    ), actual(fact) AS ({_ACTUAL}{_EXTENSION if trgm else ""}
    )
    SELECT 1 WHERE NOT EXISTS (
      SELECT FROM pg_catalog.jsonb_array_elements({expected}::pg_catalog.jsonb) AS candidate(facts)
      WHERE NOT EXISTS (
        (SELECT fact FROM pg_catalog.jsonb_array_elements(candidate.facts) AS e(fact)
         EXCEPT ALL SELECT fact FROM actual)
        UNION ALL
        (SELECT fact FROM actual
         EXCEPT ALL SELECT fact FROM pg_catalog.jsonb_array_elements(candidate.facts) AS e(fact))
      )
    )"""
    elif facts:
        data = _payload(facts)
        expected = "$gs_expected$" + data + "$gs_expected$"
        query = f"""WITH managed AS (
      {managed}
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements({expected}::pg_catalog.jsonb)
    ), actual(fact) AS ({_ACTUAL}{_EXTENSION if trgm else ""}
    )
    (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)
    UNION ALL
    (SELECT fact FROM actual EXCEPT ALL SELECT fact FROM expected)"""
    return f"""DO $gs_shape$
BEGIN
  IF EXISTS (
    {query}
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
"""
