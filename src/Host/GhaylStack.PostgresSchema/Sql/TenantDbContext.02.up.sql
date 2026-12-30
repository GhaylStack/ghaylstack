ALTER TABLE "tenant"."Tenants" ALTER COLUMN "Name" DROP NOT NULL;

ALTER TABLE "tenant"."Tenants" ALTER COLUMN "Name" DROP DEFAULT;

ALTER TABLE "tenant"."Tenants" ALTER COLUMN "Id" TYPE pg_catalog.text;
