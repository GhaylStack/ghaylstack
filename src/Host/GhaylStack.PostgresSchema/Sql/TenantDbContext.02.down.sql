DO $gs_ddl_guard$
BEGIN
    LOCK TABLE "tenant"."Tenants" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM "tenant"."Tenants" WHERE "Name" IS NULL) THEN
        RAISE EXCEPTION USING ERRCODE = '23502', MESSAGE = 'Resolve existing nulls before setting a default';
    END IF;
    ALTER TABLE "tenant"."Tenants" ALTER COLUMN "Name" SET DEFAULT ''::pg_catalog.text, ALTER COLUMN "Name" SET NOT NULL;
END;
$gs_ddl_guard$;

DO $gs_ddl_guard$
BEGIN
    LOCK TABLE "tenant"."Tenants" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM "tenant"."Tenants" WHERE pg_catalog.char_length("Id") > 64) THEN
        RAISE EXCEPTION USING ERRCODE = '22001', MESSAGE = 'Existing text exceeds the requested character limit';
    END IF;
    ALTER TABLE "tenant"."Tenants" ALTER COLUMN "Id" TYPE pg_catalog.varchar(64) USING "Id"::pg_catalog.varchar(64);
END;
$gs_ddl_guard$;
