DO $gs_transfer$
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "identity"."RoleClaims", "identity"."Roles" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"identity"."RoleClaims"'::pg_catalog.regclass, ARRAY['Id']),
        ('"identity"."Roles"'::pg_catalog.regclass, ARRAY['Id'])) AS required(rel, pk)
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
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected table visibility, behavior or primary key',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        SELECT FROM pg_catalog.pg_constraint AS ref
        WHERE ref.contype = 'f' AND ref.confrelid = '"identity"."RoleClaims"'::pg_catalog.regclass
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Role claims have inbound references that require reconciliation',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "identity"."RoleClaims" WHERE "RoleId" IS NOT NULL AND "ClaimType" IS NOT NULL AND "ClaimValue" IS NOT NULL) THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM pg_catalog.pg_attribute AS a
        WHERE a.attrelid = '"identity"."RoleClaims"'::pg_catalog.regclass
          AND a.attnum > 0 AND NOT a.attisdropped
          AND a.attname::pg_catalog.text COLLATE pg_catalog."C" NOT IN
              ('Id', 'CreatedBy', 'CreatedOn', 'TenantId', 'RoleId', 'ClaimType', 'ClaimValue')
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected claim metadata would be discarded',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        WITH duplicate_keys AS (
        SELECT "RoleId", "ClaimType", "ClaimValue", pg_catalog.min("Id") AS survivor
        FROM "identity"."RoleClaims"
        WHERE "RoleId" IS NOT NULL AND "ClaimType" IS NOT NULL AND "ClaimValue" IS NOT NULL
        GROUP BY "RoleId", "ClaimType", "ClaimValue"
        HAVING pg_catalog.count(*) > 1
        )
        SELECT 1 FROM duplicate_keys AS g
        JOIN "identity"."RoleClaims" AS c ON c."RoleId" = g."RoleId" AND c."ClaimType" = g."ClaimType" AND c."ClaimValue" = g."ClaimValue"
        JOIN "identity"."RoleClaims" AS kept ON kept."Id" = g.survivor
        LEFT JOIN "identity"."Roles" AS owner ON owner."Id" = c."RoleId"
        WHERE owner."Id" IS NULL OR (c."TenantId" IS NULL OR pg_catalog.regexp_like(c."TenantId" COLLATE pg_catalog."C", '^[[:space:]]*$'))
           OR owner."Id" COLLATE pg_catalog."C" IS DISTINCT FROM c."RoleId" COLLATE pg_catalog."C"
           OR owner."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM c."TenantId" COLLATE pg_catalog."C"
           OR c."CreatedOn" IS DISTINCT FROM kept."CreatedOn"
           OR c."RoleId" COLLATE pg_catalog."C" IS DISTINCT FROM kept."RoleId" COLLATE pg_catalog."C"
           OR c."ClaimType" COLLATE pg_catalog."C" IS DISTINCT FROM kept."ClaimType" COLLATE pg_catalog."C"
           OR c."ClaimValue" COLLATE pg_catalog."C" IS DISTINCT FROM kept."ClaimValue" COLLATE pg_catalog."C"
           OR c."CreatedBy" COLLATE pg_catalog."C" IS DISTINCT FROM kept."CreatedBy" COLLATE pg_catalog."C"
           OR c."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM kept."TenantId" COLLATE pg_catalog."C"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Role claim duplicates have ambiguous ownership or non-identical metadata',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    WITH duplicate_keys AS (
    SELECT "RoleId", "ClaimType", "ClaimValue", pg_catalog.min("Id") AS survivor
    FROM "identity"."RoleClaims"
    WHERE "RoleId" IS NOT NULL AND "ClaimType" IS NOT NULL AND "ClaimValue" IS NOT NULL
    GROUP BY "RoleId", "ClaimType", "ClaimValue"
    HAVING pg_catalog.count(*) > 1
    )
    DELETE FROM "identity"."RoleClaims" AS c USING duplicate_keys AS g
    WHERE c."RoleId" = g."RoleId" AND c."ClaimType" = g."ClaimType" AND c."ClaimValue" = g."ClaimValue" AND c."Id" > g.survivor;
    IF EXISTS (
        SELECT "RoleId", "ClaimType", "ClaimValue", pg_catalog.min("Id") AS survivor
                    FROM "identity"."RoleClaims"
                    WHERE "RoleId" IS NOT NULL AND "ClaimType" IS NOT NULL AND "ClaimValue" IS NOT NULL
                    GROUP BY "RoleId", "ClaimType", "ClaimValue"
                    HAVING pg_catalog.count(*) > 1
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Role claim duplicate remains',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

DROP INDEX "identity"."IX_RoleClaims_RoleId" RESTRICT;

CREATE UNIQUE INDEX "IX_RoleClaims_RoleId_ClaimType_ClaimValue" ON "identity"."RoleClaims" USING btree ("RoleId", "ClaimType", "ClaimValue");
