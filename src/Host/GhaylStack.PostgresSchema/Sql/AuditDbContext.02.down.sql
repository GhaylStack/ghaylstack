DO $gs_ddl_guard$
BEGIN
    LOCK TABLE "audit"."AuditRecords" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM "audit"."AuditRecords" WHERE pg_catalog.char_length("TenantId") > 64) THEN
        RAISE EXCEPTION USING ERRCODE = '22001', MESSAGE = 'Existing text exceeds the requested character limit';
    END IF;
    ALTER TABLE "audit"."AuditRecords" ALTER COLUMN "TenantId" TYPE pg_catalog.varchar(64) USING "TenantId"::pg_catalog.varchar(64);
END;
$gs_ddl_guard$;
