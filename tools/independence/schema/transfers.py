"""Build-time PostgreSQL 18 data steps for the reviewed historical boundaries.

Each result belongs in the same READ COMMITTED transaction as its surrounding
DDL and EF history operation. The caller verifies routing, complete schema and
history, ownership, independent backups, write fencing and bounded timeouts.
"""

import hashlib
import json
from textwrap import dedent, indent


_RECOVERY = (
    "Stop writers. Use the version-matched offline operator procedure to archive, "
    "verify ownership and reconcile preserved originals before retrying."
)
_C = 'COLLATE pg_catalog."C"'


def _sql(text):
    return dedent(text).strip()


def _nest(text):
    return indent(_sql(text), "    ")


def _require_absent(query, reason):
    return (
        f"IF EXISTS (\n{_nest(query)}\n) THEN\n"
        f"    RAISE EXCEPTION USING MESSAGE = '{reason}',\n"
        f"        HINT = '{_RECOVERY}';\n"
        "END IF;"
    )


def _empty(table, condition="TRUE"):
    return f"IF NOT EXISTS (SELECT 1 FROM {table} WHERE {condition}) THEN RETURN; END IF;"


def _block(*steps, declarations=""):
    declare = f"DECLARE\n{_nest(declarations)}\n" if declarations else ""
    steps = (_sql("""
        IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
            RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
        END IF;
    """), *steps)
    body = "\n".join(_nest(s) for s in steps)
    return f"DO $gs_transfer$\n{declare}BEGIN\n{body}\nEND;\n$gs_transfer$;"


def _lock(*relations):
    """Keep writers fenced through all dependent DDL. Reject invisible or ambiguous rows."""
    keys = {
        "InboxMessages": "ARRAY['Id', 'HandlerName']",
        "__EFMigrationsHistory": "ARRAY['MigrationId']",
    }
    values = []
    for relation in relations:
        name = relation.split(".")[1].strip('"')
        key = keys.get(name, "ARRAY['Id']")
        values.append(f"('{relation}'::pg_catalog.regclass, {key})")
    required = ",\n        ".join(values)
    check = _require_absent(f"""
        SELECT 1
        FROM (VALUES {required}) AS required(rel, pk)
        JOIN pg_catalog.pg_class AS r ON r.oid = required.rel
        WHERE r.relkind <> 'r' OR r.relpersistence <> 'p' OR r.relrowsecurity
           OR r.relispartition OR r.relhassubclass OR r.relhasrules
           OR EXISTS (
                SELECT 1 FROM pg_catalog.pg_trigger AS tr
                WHERE tr.tgrelid = r.oid AND NOT tr.tgisinternal
           )
           OR NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indrelid = r.oid AND ix.indisprimary AND ix.indisvalid
                  AND ix.indisready AND ix.indislive AND ix.indimmediate
                  AND required.pk = ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = r.oid AND a.attnum = k.num
                      WHERE k.pos <= ix.indnkeyatts
                      ORDER BY k.pos
                  )
           )
    """, "Unexpected table visibility, behavior or primary key")
    return f"LOCK TABLE {', '.join(relations)} IN SHARE ROW EXCLUSIVE MODE NOWAIT;\n{check}"


def _blank(value):
    return f"({value} IS NULL OR pg_catalog.regexp_like({value} {_C}, '^[[:space:]]*$'))"


def _parent_currency(wallet):
    if wallet:
        child, parent = '"billing"."WalletTransactions"', '"billing"."Wallets"'
        field, ref = '"Currency"', '"WalletId"'
        scope = f'AND c."TenantId" {_C} = p."TenantId" {_C}'
    else:
        child, parent = '"billing"."InvoiceLineItems"', '"billing"."Invoices"'
        field, ref = '"AmountCurrency"', '"InvoiceId"'
        # InvoiceLineItems has no independent TenantId at this boundary.
        scope = ""
    match = f'c.{ref} = p."Id" {scope}'.rstrip()
    mismatch = f'c.{field} {_C} IS DISTINCT FROM p."Currency" {_C}'
    return _block(
        _lock(child, parent),
        _empty(child),
        _require_absent(f"""
            SELECT 1 FROM {child} AS c
            LEFT JOIN {parent} AS p ON {match}
            WHERE p."Id" IS NULL OR {_blank('p."TenantId"')}
               OR {_blank('p."Currency"')} OR pg_catalog.length(p."Currency") > 8
               OR (c.{field} IS NOT NULL AND {mismatch})
        """, "Missing or mismatched billing owner or conflicting child currency"),
        f"""
            UPDATE {child} AS c
            SET {field} = p."Currency"
            FROM {parent} AS p
            WHERE {match} AND c.{field} IS NULL;
        """,
        _require_absent(f"""
            SELECT 1 FROM {child} AS c
            LEFT JOIN {parent} AS p ON {match}
            WHERE p."Id" IS NULL OR c.{field} IS NULL OR {mismatch}
        """, "Incomplete billing currency transfer"),
    )


def _annual_currency():
    plans = '"billing"."Plans"'
    mismatch = f'"AnnualPriceCurrency" {_C} IS DISTINCT FROM "Currency" {_C}'
    return _block(
        _lock(plans),
        _empty(plans, '"AnnualPrice" IS NOT NULL OR "AnnualPriceCurrency" IS NOT NULL'),
        _require_absent(f"""
            SELECT 1 FROM {plans}
            WHERE ("AnnualPrice" IS NULL AND "AnnualPriceCurrency" IS NOT NULL)
               OR ("AnnualPrice" IS NOT NULL AND (
                   {_blank('"Currency"')} OR pg_catalog.length("Currency") > 8
                   OR ("AnnualPriceCurrency" IS NOT NULL AND {mismatch})
               ))
        """, "Missing, orphaned or conflicting annual currency"),
        f"""
            UPDATE {plans}
            SET "AnnualPriceCurrency" = "Currency"
            WHERE "AnnualPrice" IS NOT NULL AND "AnnualPriceCurrency" IS NULL;
        """,
        _require_absent(f"""
            SELECT 1 FROM {plans}
            WHERE ("AnnualPrice" IS NULL AND "AnnualPriceCurrency" IS NOT NULL)
               OR ("AnnualPrice" IS NOT NULL AND {mismatch})
        """, "Incomplete annual currency transfer"),
    )


_PRODUCTS = '"catalog"."Products"'
_IMAGES = '"catalog"."ProductImages"'


def _new_images():
    # Neither relation has TenantId yet. Ownership is via the original product.
    eligible = '''p."ImageUrl" IS NOT NULL AND pg_catalog.length(pg_catalog.btrim(p."ImageUrl", ' ')) > 0'''
    return _block(
        _lock(_PRODUCTS, _IMAGES),
        _require_absent(f"SELECT 1 FROM {_IMAGES}", "Unexpected pre-existing product images"),
        _empty(_PRODUCTS, '"ImageUrl" IS NOT NULL'),
        _require_absent(f"""
            SELECT 1 FROM {_PRODUCTS} AS p
            WHERE p."ImageUrl" IS NOT NULL
              AND (pg_catalog.length(pg_catalog.btrim(p."ImageUrl", ' ')) = 0
                   OR pg_catalog.length(p."ImageUrl") > 512
                   OR COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc") IS NULL)
        """, "A legacy URL or timestamp cannot be preserved without a separate archive"),
        f"""
            INSERT INTO {_IMAGES}
                ("Id", "ProductId", "FileAssetId", "Url", "IsThumbnail", "SortOrder", "CreatedAtUtc")
            SELECT pg_catalog.gen_random_uuid(), p."Id", NULL, p."ImageUrl", TRUE, 0,
                   COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc")
            FROM {_PRODUCTS} AS p
            WHERE {eligible};
        """,
        _require_absent(f"""
            SELECT 1
            FROM (
                SELECT p."Id", p."ImageUrl", COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc") AS stamp
                FROM {_PRODUCTS} AS p WHERE {eligible}
            ) AS original
            FULL JOIN {_IMAGES} AS img ON original."Id" = img."ProductId"
            WHERE original."Id" IS NULL OR img."Id" IS NULL
               OR img."FileAssetId" IS NOT NULL OR img."IsThumbnail" IS NOT TRUE
               OR img."SortOrder" IS DISTINCT FROM 0
               OR img."CreatedAtUtc" IS DISTINCT FROM original.stamp
               OR img."Url" {_C} IS DISTINCT FROM original."ImageUrl" {_C}
            UNION ALL
            SELECT 1 FROM {_IMAGES} GROUP BY "ProductId" HAVING pg_catalog.count(*) > 1
        """, "Product image correspondence failed"),
    )


def _restore_images():
    # A populated child relation cannot be represented by a single URL, even
    # for a canonical thumbnail: its UUID has no surviving destination.
    return _block(
        _lock(_PRODUCTS, _IMAGES),
        _require_absent(f"""
            SELECT 1 FROM {_PRODUCTS} WHERE "ImageUrl" IS NOT NULL
        """, "Unexpected existing reverse URL destination"),
        _empty(_IMAGES),
        _require_absent(f"""
            SELECT 1 FROM {_IMAGES} AS img
            LEFT JOIN {_PRODUCTS} AS p ON p."Id" = img."ProductId"
            GROUP BY p."Id", img."ProductId"
            HAVING p."Id" IS NULL OR pg_catalog.count(*) <> 1
                OR pg_catalog.count(*) FILTER (WHERE img."IsThumbnail" IS TRUE) <> 1
                OR pg_catalog.length(pg_catalog.max(img."Url")
                   FILTER (WHERE img."IsThumbnail" IS TRUE)) > 512
        """, "Missing product, ambiguous thumbnail or URL outside the legacy limit"),
        """
            RAISE EXCEPTION USING MESSAGE = 'A reverse URL cannot retain image identity or metadata',
                HINT = 'Use the version-matched offline operator procedure and restore the verified originals.';
        """,
    )


_HISTORY = '"public"."__EFMigrationsHistory"'
_INBOX = "InboxMessages"
_OUTBOX = "OutboxMessages"
_STORES = {
    # (field, PostgreSQL format_type, required). Lease fields are never copied.
    _OUTBOX: (
        ("Id", "uuid", True),
        ("CreatedOnUtc", "timestamp with time zone", True),
        ("Type", "character varying(512)", True),
        ("Payload", "text", True),
        ("TenantId", "character varying(64)", False),
        ("CorrelationId", "character varying(128)", False),
        ("ProcessedOnUtc", "timestamp with time zone", False),
        ("RetryCount", "integer", True),
        ("LastError", "text", False),
        ("IsDead", "boolean", True),
        ("NextRetryAt", "timestamp with time zone", False),
    ),
    _INBOX: (
        ("Id", "uuid", True),
        ("EventType", "character varying(512)", True),
        ("HandlerName", "character varying(256)", True),
        ("ProcessedOnUtc", "timestamp with time zone", True),
        ("TenantId", "character varying(64)", False),
    ),
}
_LEASES = (("ClaimedBy", "character varying(128)", False),
           ("ClaimedUntilUtc", "timestamp with time zone", False))


def _message_shape():
    """Validate all source columns and the two supported Eventing prefixes."""
    shapes = []
    for store, columns in _STORES.items():
        leases = _LEASES if store == _OUTBOX else ()
        fields = ",\n                        ".join(
            f"('{name}', '{type_name}', {str(required).upper()}, {str(i >= len(columns)).upper()})"
            for i, (name, type_name, required) in enumerate(columns + leases)
        )
        shapes.append(f"""
                SELECT r.rel, field.name, field.kind, field.required
                FROM (VALUES
                    ('"identity"."{store}"'::pg_catalog.regclass, FALSE),
                    ('"framework"."{store}"'::pg_catalog.regclass, has_lease)
                ) AS r(rel, leased)
                CROSS JOIN (VALUES
                        {fields}
                ) AS field(name, kind, required, lease_only)
                WHERE NOT field.lease_only OR r.leased""")
    expected = "\n                UNION ALL".join(shapes)
    return _require_absent(f"""
            WITH expected AS ({expected}
            ), actual AS (
                SELECT a.attrelid, a.attname, a.attnotnull, a.atthasdef,
                       a.attgenerated, a.attidentity,
                       pg_catalog.format_type(a.atttypid, a.atttypmod) AS kind
                FROM pg_catalog.pg_attribute AS a
                WHERE a.attrelid IN (SELECT rel FROM expected)
                  AND a.attnum > 0 AND NOT a.attisdropped
            )
            SELECT 1 FROM expected AS e
            FULL JOIN actual AS a ON e.rel = a.attrelid AND e.name {_C} = a.attname::pg_catalog.text
            WHERE e.rel IS NULL OR a.attrelid IS NULL OR e.kind {_C} <> a.kind
               OR e.required <> a.attnotnull OR a.atthasdef
               OR a.attgenerated <> '' OR a.attidentity <> ''
    """, "Unrecognized Identity or Eventing message columns")


def _lease_index():
    return _require_absent("""
        SELECT 1
        WHERE has_lease IS DISTINCT FROM
              (pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"') IS NOT NULL)
           OR (has_lease AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indexrelid = pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"')
                  AND ix.indrelid = '"framework"."OutboxMessages"'::pg_catalog.regclass
                  AND ix.indisvalid AND ix.indisready AND ix.indislive
                  AND NOT ix.indisunique AND ix.indpred IS NULL AND ix.indnatts = 4
                  AND ix.indnkeyatts = 4
                  AND ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = ix.indrelid AND a.attnum = k.num
                      ORDER BY k.pos
                  ) = ARRAY['IsDead', 'ProcessedOnUtc', 'ClaimedUntilUtc', 'CreatedOnUtc']
           ))
    """, "Eventing lease index and history disagree")


def _message_key(store):
    # Use the key's normal collation to identify possible conflicts. Compare
    # the complete records byte-exactly before treating a key as transferred.
    key = 'src."Id" = dst."Id"'
    if store == _INBOX:
        key += ' AND src."HandlerName" = dst."HandlerName"'
    return key


def _compare_messages(store, *, require_coverage):
    fields = []
    for name, kind, _ in _STORES[store]:
        collation = f" {_C}" if kind == "text" or kind.startswith("character") else ""
        fields.append(f'src."{name}"{collation} IS DISTINCT FROM dst."{name}"{collation}')
    if require_coverage:
        fields.insert(0, 'dst."Id" IS NULL')
    different = "\n           OR ".join(fields)
    join = "LEFT JOIN" if require_coverage else "JOIN"
    return _require_absent(f"""
        SELECT 1 FROM "identity"."{store}" AS src
        {join} "framework"."{store}" AS dst ON {_message_key(store)}
        WHERE {different}
    """, f"Incomplete or conflicting {store} transfer")


def _messages(store):
    target = f'"framework"."{store}"'
    source = f'"identity"."{store}"'
    columns = ", ".join(f'"{name}"' for name, _, _ in _STORES[store])
    projected = ", ".join(f'src."{name}"' for name, _, _ in _STORES[store])
    # Both legacy stores are retired after this pair. Check both before the
    # first insert; check both again before the first table can be removed.
    checks = [_compare_messages(store, require_coverage=False)]
    proof = [_compare_messages(store, require_coverage=True)]
    if store == _OUTBOX:
        checks.append(_compare_messages(_INBOX, require_coverage=False))
    else:
        proof.append(_compare_messages(_OUTBOX, require_coverage=True))
    return _block(
        _lock(_HISTORY, '"identity"."OutboxMessages"', '"identity"."InboxMessages"'),
        f"""
            SELECT EXISTS (SELECT 1 FROM {_HISTORY}
                           WHERE "MigrationId" {_C} = '20260807062955_EventingSchema'),
                   EXISTS (SELECT 1 FROM {_HISTORY}
                           WHERE "MigrationId" {_C} = '20260807073222_OutboxClaimLease')
            INTO has_eventing, has_lease;
            outbox_present := pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NOT NULL;
            inbox_present := pg_catalog.to_regclass('"framework"."InboxMessages"') IS NOT NULL;
            sources_empty := NOT EXISTS (SELECT 1 FROM "identity"."OutboxMessages")
                         AND NOT EXISTS (SELECT 1 FROM "identity"."InboxMessages");
            IF NOT has_eventing AND NOT has_lease AND NOT outbox_present AND NOT inbox_present
               AND pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"') IS NULL
               AND sources_empty THEN
                RETURN;
            END IF;
            IF NOT has_eventing OR NOT outbox_present OR NOT inbox_present THEN
                RAISE EXCEPTION USING MESSAGE = 'Identity retirement requires consistent local Eventing stores',
                    HINT = 'Verify both source archives and apply Eventing on this same database before retrying.';
            END IF;
        """,
        _lock('"framework"."OutboxMessages"', '"framework"."InboxMessages"'),
        _message_shape(),
        _lease_index(),
        "IF sources_empty THEN RETURN; END IF;",
        *checks,
        f"""
            INSERT INTO {target} ({columns})
            SELECT {projected}
            FROM {source} AS src
            WHERE NOT EXISTS (
                SELECT 1 FROM {target} AS dst WHERE {_message_key(store)}
            );
        """,
        *proof,
        declarations="""
            has_eventing boolean;
            has_lease boolean;
            outbox_present boolean;
            inbox_present boolean;
            sources_empty boolean;
        """,
    )


def _role_claims(*, inspect_only=False):
    claims = '"identity"."RoleClaims"'
    roles = '"identity"."Roles"'
    key = ('"RoleId"', '"ClaimType"', '"ClaimValue"')
    complete = " AND ".join(f"{field} IS NOT NULL" for field in key)
    match = " AND ".join(f"c.{field} = g.{field}" for field in key)
    groups = f"""SELECT "RoleId", "ClaimType", "ClaimValue", pg_catalog.min("Id") AS survivor
            FROM {claims}
            WHERE {complete}
            GROUP BY "RoleId", "ClaimType", "ClaimValue"
            HAVING pg_catalog.count(*) > 1"""
    metadata = [*key, '"CreatedBy"', '"TenantId"']
    different = "\n               OR ".join(
        f"c.{field} {_C} IS DISTINCT FROM kept.{field} {_C}" for field in metadata
    )
    checks = [
        # Foreign-key actions run through internal triggers. A delete here must
        # never cascade into a private extension or rewrite a dependent row.
        _require_absent(f"""
            SELECT FROM pg_catalog.pg_constraint AS ref
            WHERE ref.contype = 'f' AND ref.confrelid = '{claims}'::pg_catalog.regclass
        """, "Role claims have inbound references that require reconciliation"),
        _empty(claims, complete),
        _require_absent(f"""
            SELECT 1 FROM pg_catalog.pg_attribute AS a
            WHERE a.attrelid = '{claims}'::pg_catalog.regclass
              AND a.attnum > 0 AND NOT a.attisdropped
              AND a.attname::pg_catalog.text {_C} NOT IN
                  ('Id', 'CreatedBy', 'CreatedOn', 'TenantId', 'RoleId', 'ClaimType', 'ClaimValue')
        """, "Unexpected claim metadata would be discarded"),
        _require_absent(f"""
            WITH duplicate_keys AS (
            {groups}
            )
            SELECT 1 FROM duplicate_keys AS g
            JOIN {claims} AS c ON {match}
            JOIN {claims} AS kept ON kept."Id" = g.survivor
            LEFT JOIN {roles} AS owner ON owner."Id" = c."RoleId"
            WHERE owner."Id" IS NULL OR {_blank('c."TenantId"')}
               OR owner."Id" {_C} IS DISTINCT FROM c."RoleId" {_C}
               OR owner."TenantId" {_C} IS DISTINCT FROM c."TenantId" {_C}
               OR c."CreatedOn" IS DISTINCT FROM kept."CreatedOn"
               OR {different}
        """, "Role claim duplicates have ambiguous ownership or non-identical metadata"),
    ]
    if inspect_only:
        return "DO $gs_claims$\nBEGIN\n" + "\n".join(_nest(s) for s in checks) + "\nEND;\n$gs_claims$;"
    return _block(
        _lock(claims, roles),
        *checks,
        f"""
            WITH duplicate_keys AS (
            {groups}
            )
            DELETE FROM {claims} AS c USING duplicate_keys AS g
            WHERE {match} AND c."Id" > g.survivor;
        """,
        _require_absent(groups, "Role claim duplicate remains"),
    )


def inspect_claims():
    """Use the identical ownership predicate before any irreversible earlier step."""
    return _role_claims(inspect_only=True)


# SHA-256 of each complete canonical declaration. Pinning includes guards and
# requirements so a newly introduced variant cannot inherit stale SQL. Only
# compile-time constants enter the SQL, never supplied identifiers or values.
_RENDERERS = {
    "ee80f7d73ac712c585b21cdd2afd7074bb272993e242590d5724c18f7e97d02a": lambda: _parent_currency(True),
    "decc2fe1dd623f85370f5c8b93d40dbcaffa19b05df2a04dca768ce36c4d6db0": lambda: _parent_currency(False),
    "718d330a707310267f63c3690775b30cecbf000021db662c6041eb799323a6c3": _annual_currency,
    "2352b4f7bb10b25409cc7d4139aac466c8afe5a787af4f4d785f4e507436e1f5": _new_images,
    "d5413d28d58d452fea8465581d30d520d671ba7e35126d016df0f9eb12a76041": _restore_images,
    "6178314b380e0f30d7f4d9702474ccfcc8825b5ef91fba6dc570cdcb7af5a5e0": lambda: _messages(_OUTBOX),
    "6d46cce525576cf4970c2775dbc840d01419fc48c0697703d9b1082996812b6b": lambda: _messages(_INBOX),
    "f6dfdbae1d44fa007d3df955d0ca493f779e2295c710113f3c676e29777caf53": _role_claims,
}


def render(effect: dict) -> str:
    """Return one terminated PostgreSQL command for an exact data declaration."""
    if not isinstance(effect, dict) or effect.get("kind") != "data":
        raise ValueError("Expected a complete data effect")
    try:
        payload = json.dumps(effect, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)
        renderer = _RENDERERS[hashlib.sha256(payload.encode("utf-8")).hexdigest()]
    except (KeyError, TypeError, ValueError) as exc:
        raise ValueError("Unknown or changed data declaration") from exc
    return renderer()
