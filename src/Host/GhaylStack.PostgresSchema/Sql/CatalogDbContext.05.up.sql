CREATE TABLE "catalog"."ProductImages" (
    "Id" pg_catalog.uuid NOT NULL,
    "ProductId" pg_catalog.uuid NOT NULL,
    "FileAssetId" pg_catalog.uuid,
    "Url" pg_catalog.varchar(2048) NOT NULL,
    "IsThumbnail" pg_catalog.bool NOT NULL,
    "SortOrder" pg_catalog.int4 NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_ProductImages" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_ProductImages_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "catalog"."Products" ("Id") ON DELETE CASCADE
);

CREATE UNIQUE INDEX "IX_ProductImages_ProductId_Thumbnail" ON "catalog"."ProductImages" USING btree ("ProductId") WHERE "IsThumbnail" = TRUE;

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
        SELECT 1 FROM "catalog"."ProductImages"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected pre-existing product images',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "catalog"."Products" WHERE "ImageUrl" IS NOT NULL) THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "catalog"."Products" AS p
        WHERE p."ImageUrl" IS NOT NULL
          AND (pg_catalog.length(pg_catalog.btrim(p."ImageUrl", ' ')) = 0
               OR pg_catalog.length(p."ImageUrl") > 512
               OR COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc") IS NULL)
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'A legacy URL or timestamp cannot be preserved without a separate archive',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    INSERT INTO "catalog"."ProductImages"
        ("Id", "ProductId", "FileAssetId", "Url", "IsThumbnail", "SortOrder", "CreatedAtUtc")
    SELECT pg_catalog.gen_random_uuid(), p."Id", NULL, p."ImageUrl", TRUE, 0,
           COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc")
    FROM "catalog"."Products" AS p
    WHERE p."ImageUrl" IS NOT NULL AND pg_catalog.length(pg_catalog.btrim(p."ImageUrl", ' ')) > 0;
    IF EXISTS (
        SELECT 1
        FROM (
            SELECT p."Id", p."ImageUrl", COALESCE(p."UpdatedAtUtc", p."CreatedAtUtc") AS stamp
            FROM "catalog"."Products" AS p WHERE p."ImageUrl" IS NOT NULL AND pg_catalog.length(pg_catalog.btrim(p."ImageUrl", ' ')) > 0
        ) AS original
        FULL JOIN "catalog"."ProductImages" AS img ON original."Id" = img."ProductId"
        WHERE original."Id" IS NULL OR img."Id" IS NULL
           OR img."FileAssetId" IS NOT NULL OR img."IsThumbnail" IS NOT TRUE
           OR img."SortOrder" IS DISTINCT FROM 0
           OR img."CreatedAtUtc" IS DISTINCT FROM original.stamp
           OR img."Url" COLLATE pg_catalog."C" IS DISTINCT FROM original."ImageUrl" COLLATE pg_catalog."C"
        UNION ALL
        SELECT 1 FROM "catalog"."ProductImages" GROUP BY "ProductId" HAVING pg_catalog.count(*) > 1
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Product image correspondence failed',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

ALTER TABLE "catalog"."Products" DROP COLUMN "ImageUrl" RESTRICT;
