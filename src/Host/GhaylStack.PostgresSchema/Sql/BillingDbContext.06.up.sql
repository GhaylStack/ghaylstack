ALTER TABLE "billing"."WalletTransactions" ADD COLUMN "Currency" pg_catalog.varchar(8);

ALTER TABLE "billing"."InvoiceLineItems" ADD COLUMN "AmountCurrency" pg_catalog.varchar(8);

ALTER TABLE "billing"."Plans" ADD COLUMN "AnnualPriceCurrency" pg_catalog.varchar(8);

DO $gs_transfer$
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "billing"."WalletTransactions", "billing"."Wallets" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"billing"."WalletTransactions"'::pg_catalog.regclass, ARRAY['Id']),
        ('"billing"."Wallets"'::pg_catalog.regclass, ARRAY['Id'])) AS required(rel, pk)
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
    IF NOT EXISTS (SELECT 1 FROM "billing"."WalletTransactions" WHERE TRUE) THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "billing"."WalletTransactions" AS c
        LEFT JOIN "billing"."Wallets" AS p ON c."WalletId" = p."Id" AND c."TenantId" COLLATE pg_catalog."C" = p."TenantId" COLLATE pg_catalog."C"
        WHERE p."Id" IS NULL OR (p."TenantId" IS NULL OR pg_catalog.regexp_like(p."TenantId" COLLATE pg_catalog."C", '^[[:space:]]*$'))
           OR (p."Currency" IS NULL OR pg_catalog.regexp_like(p."Currency" COLLATE pg_catalog."C", '^[[:space:]]*$')) OR pg_catalog.length(p."Currency") > 8
           OR (c."Currency" IS NOT NULL AND c."Currency" COLLATE pg_catalog."C" IS DISTINCT FROM p."Currency" COLLATE pg_catalog."C")
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Missing or mismatched billing owner or conflicting child currency',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    UPDATE "billing"."WalletTransactions" AS c
    SET "Currency" = p."Currency"
    FROM "billing"."Wallets" AS p
    WHERE c."WalletId" = p."Id" AND c."TenantId" COLLATE pg_catalog."C" = p."TenantId" COLLATE pg_catalog."C" AND c."Currency" IS NULL;
    IF EXISTS (
        SELECT 1 FROM "billing"."WalletTransactions" AS c
        LEFT JOIN "billing"."Wallets" AS p ON c."WalletId" = p."Id" AND c."TenantId" COLLATE pg_catalog."C" = p."TenantId" COLLATE pg_catalog."C"
        WHERE p."Id" IS NULL OR c."Currency" IS NULL OR c."Currency" COLLATE pg_catalog."C" IS DISTINCT FROM p."Currency" COLLATE pg_catalog."C"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete billing currency transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

DO $gs_transfer$
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "billing"."InvoiceLineItems", "billing"."Invoices" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"billing"."InvoiceLineItems"'::pg_catalog.regclass, ARRAY['Id']),
        ('"billing"."Invoices"'::pg_catalog.regclass, ARRAY['Id'])) AS required(rel, pk)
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
    IF NOT EXISTS (SELECT 1 FROM "billing"."InvoiceLineItems" WHERE TRUE) THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "billing"."InvoiceLineItems" AS c
        LEFT JOIN "billing"."Invoices" AS p ON c."InvoiceId" = p."Id"
        WHERE p."Id" IS NULL OR (p."TenantId" IS NULL OR pg_catalog.regexp_like(p."TenantId" COLLATE pg_catalog."C", '^[[:space:]]*$'))
           OR (p."Currency" IS NULL OR pg_catalog.regexp_like(p."Currency" COLLATE pg_catalog."C", '^[[:space:]]*$')) OR pg_catalog.length(p."Currency") > 8
           OR (c."AmountCurrency" IS NOT NULL AND c."AmountCurrency" COLLATE pg_catalog."C" IS DISTINCT FROM p."Currency" COLLATE pg_catalog."C")
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Missing or mismatched billing owner or conflicting child currency',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    UPDATE "billing"."InvoiceLineItems" AS c
    SET "AmountCurrency" = p."Currency"
    FROM "billing"."Invoices" AS p
    WHERE c."InvoiceId" = p."Id" AND c."AmountCurrency" IS NULL;
    IF EXISTS (
        SELECT 1 FROM "billing"."InvoiceLineItems" AS c
        LEFT JOIN "billing"."Invoices" AS p ON c."InvoiceId" = p."Id"
        WHERE p."Id" IS NULL OR c."AmountCurrency" IS NULL OR c."AmountCurrency" COLLATE pg_catalog."C" IS DISTINCT FROM p."Currency" COLLATE pg_catalog."C"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete billing currency transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

DO $gs_transfer$
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "billing"."Plans" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"billing"."Plans"'::pg_catalog.regclass, ARRAY['Id'])) AS required(rel, pk)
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
    IF NOT EXISTS (SELECT 1 FROM "billing"."Plans" WHERE "AnnualPrice" IS NOT NULL OR "AnnualPriceCurrency" IS NOT NULL) THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "billing"."Plans"
        WHERE ("AnnualPrice" IS NULL AND "AnnualPriceCurrency" IS NOT NULL)
           OR ("AnnualPrice" IS NOT NULL AND (
               ("Currency" IS NULL OR pg_catalog.regexp_like("Currency" COLLATE pg_catalog."C", '^[[:space:]]*$')) OR pg_catalog.length("Currency") > 8
               OR ("AnnualPriceCurrency" IS NOT NULL AND "AnnualPriceCurrency" COLLATE pg_catalog."C" IS DISTINCT FROM "Currency" COLLATE pg_catalog."C")
           ))
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Missing, orphaned or conflicting annual currency',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    UPDATE "billing"."Plans"
    SET "AnnualPriceCurrency" = "Currency"
    WHERE "AnnualPrice" IS NOT NULL AND "AnnualPriceCurrency" IS NULL;
    IF EXISTS (
        SELECT 1 FROM "billing"."Plans"
        WHERE ("AnnualPrice" IS NULL AND "AnnualPriceCurrency" IS NOT NULL)
           OR ("AnnualPrice" IS NOT NULL AND "AnnualPriceCurrency" COLLATE pg_catalog."C" IS DISTINCT FROM "Currency" COLLATE pg_catalog."C")
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete annual currency transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

ALTER TABLE "billing"."WalletTransactions" ALTER COLUMN "Currency" SET NOT NULL;

ALTER TABLE "billing"."InvoiceLineItems" ALTER COLUMN "AmountCurrency" SET NOT NULL;
