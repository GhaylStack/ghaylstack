DO $gs_fence$
BEGIN
    LOCK TABLE "tenant"."TenantProvisioningSteps" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tenant"."TenantProvisioningSteps" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tenant"."TenantProvisioningSteps" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tenant"."Tenants" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tenant"."Tenants" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tenant"."Tenants" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tenant"."TenantProvisionings" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tenant"."TenantProvisionings" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tenant"."TenantProvisionings" RESTRICT;
