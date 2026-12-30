DO $gs_fence$
BEGIN
    LOCK TABLE "audit"."AuditRecords" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "audit"."AuditRecords" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "audit"."AuditRecords" RESTRICT;
