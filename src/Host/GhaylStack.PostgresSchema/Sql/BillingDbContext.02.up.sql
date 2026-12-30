DROP INDEX "billing"."ux_invoices_tenant_period" RESTRICT;

ALTER TABLE "billing"."Plans" ADD COLUMN "AnnualPrice" pg_catalog.numeric(18,4);

ALTER TABLE "billing"."Plans" ADD COLUMN "Interval" pg_catalog.int4 DEFAULT 0 NOT NULL;

ALTER TABLE "billing"."Invoices" ADD COLUMN "PeriodEndUtc" pg_catalog.timestamptz;

ALTER TABLE "billing"."Invoices" ADD COLUMN "PeriodStartUtc" pg_catalog.timestamptz;

ALTER TABLE "billing"."Invoices" ADD COLUMN "Purpose" pg_catalog.int4 DEFAULT 0 NOT NULL;

CREATE UNIQUE INDEX "ux_invoices_tenant_period_purpose" ON "billing"."Invoices" USING btree ("TenantId", "PeriodYear", "PeriodMonth", "Purpose");
