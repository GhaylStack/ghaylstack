DO $gs_fence$
BEGIN
    LOCK TABLE "tenant"."Tenants" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tenant"."Tenants" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "tenant"."Tenants" DROP COLUMN "Plan" RESTRICT;

ALTER TABLE "tenant"."Tenants" DROP COLUMN "QuotaLimits" RESTRICT;
