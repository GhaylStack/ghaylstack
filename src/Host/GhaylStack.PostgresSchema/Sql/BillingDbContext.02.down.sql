DROP INDEX "billing"."ux_invoices_tenant_period_purpose" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Plans" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Plans" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "billing"."Plans" DROP COLUMN "AnnualPrice" RESTRICT;

ALTER TABLE "billing"."Plans" DROP COLUMN "Interval" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Invoices" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Invoices" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "billing"."Invoices" DROP COLUMN "PeriodEndUtc" RESTRICT;

ALTER TABLE "billing"."Invoices" DROP COLUMN "PeriodStartUtc" RESTRICT;

ALTER TABLE "billing"."Invoices" DROP COLUMN "Purpose" RESTRICT;

CREATE UNIQUE INDEX "ux_invoices_tenant_period" ON "billing"."Invoices" USING btree ("TenantId", "PeriodYear", "PeriodMonth");
