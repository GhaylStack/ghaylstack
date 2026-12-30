DO $gs_fence$
BEGIN
    LOCK TABLE "tenant"."TenantExpiryNotices" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tenant"."TenantExpiryNotices" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tenant"."TenantExpiryNotices" RESTRICT;
