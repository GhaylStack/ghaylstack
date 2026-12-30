ALTER TABLE "catalog"."Products" ADD COLUMN "ImageUrl" pg_catalog.varchar(512);

DO $gs_transfer$
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "catalog"."Products", "catalog"."ProductImages" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"catalog"."Products"'::pg_catalog.regclass, ARRAY['Id']),
        ('"catalog"."ProductImages"'::pg_catalog.regclass, ARRAY['Id'])) AS required(rel, pk)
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
        SELECT 1 FROM "catalog"."Products" WHERE "ImageUrl" IS NOT NULL
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected existing reverse URL destination',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "catalog"."ProductImages" WHERE TRUE) THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "catalog"."ProductImages" AS img
        LEFT JOIN "catalog"."Products" AS p ON p."Id" = img."ProductId"
        GROUP BY p."Id", img."ProductId"
        HAVING p."Id" IS NULL OR pg_catalog.count(*) <> 1
            OR pg_catalog.count(*) FILTER (WHERE img."IsThumbnail" IS TRUE) <> 1
            OR pg_catalog.length(pg_catalog.max(img."Url")
               FILTER (WHERE img."IsThumbnail" IS TRUE)) > 512
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Missing product, ambiguous thumbnail or URL outside the legacy limit',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    RAISE EXCEPTION USING MESSAGE = 'A reverse URL cannot retain image identity or metadata',
        HINT = 'Use the version-matched offline operator procedure and restore the verified originals.';
END;
$gs_transfer$;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."ProductImages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."ProductImages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "catalog"."ProductImages" RESTRICT;
