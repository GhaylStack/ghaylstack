DO $gs_ddl_guard$
BEGIN
    LOCK TABLE "tenant"."TenantThemes" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM "tenant"."TenantThemes" WHERE pg_catalog.char_length("LogoUrl") > 500) THEN
        RAISE EXCEPTION USING ERRCODE = '22001', MESSAGE = 'Existing text exceeds the requested character limit';
    END IF;
    ALTER TABLE "tenant"."TenantThemes" ALTER COLUMN "LogoUrl" TYPE pg_catalog.varchar(500) USING "LogoUrl"::pg_catalog.varchar(500);
END;
$gs_ddl_guard$;

DO $gs_ddl_guard$
BEGIN
    LOCK TABLE "tenant"."TenantThemes" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM "tenant"."TenantThemes" WHERE pg_catalog.char_length("LogoDarkUrl") > 500) THEN
        RAISE EXCEPTION USING ERRCODE = '22001', MESSAGE = 'Existing text exceeds the requested character limit';
    END IF;
    ALTER TABLE "tenant"."TenantThemes" ALTER COLUMN "LogoDarkUrl" TYPE pg_catalog.varchar(500) USING "LogoDarkUrl"::pg_catalog.varchar(500);
END;
$gs_ddl_guard$;

DO $gs_ddl_guard$
BEGIN
    LOCK TABLE "tenant"."TenantThemes" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM "tenant"."TenantThemes" WHERE pg_catalog.char_length("FaviconUrl") > 500) THEN
        RAISE EXCEPTION USING ERRCODE = '22001', MESSAGE = 'Existing text exceeds the requested character limit';
    END IF;
    ALTER TABLE "tenant"."TenantThemes" ALTER COLUMN "FaviconUrl" TYPE pg_catalog.varchar(500) USING "FaviconUrl"::pg_catalog.varchar(500);
END;
$gs_ddl_guard$;
