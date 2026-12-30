ALTER TABLE "tenant"."Tenants" ADD COLUMN "Plan" pg_catalog.varchar(64);

ALTER TABLE "tenant"."Tenants" ADD COLUMN "QuotaLimits" pg_catalog.jsonb DEFAULT '{}'::pg_catalog.jsonb NOT NULL;
