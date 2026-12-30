CREATE SCHEMA IF NOT EXISTS "tenant";

CREATE TABLE "tenant"."TenantProvisionings" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "CorrelationId" pg_catalog.text NOT NULL,
    "Status" pg_catalog.int4 NOT NULL,
    "CurrentStep" pg_catalog.text,
    "Error" pg_catalog.text,
    "JobId" pg_catalog.text,
    "CreatedUtc" pg_catalog.timestamptz NOT NULL,
    "StartedUtc" pg_catalog.timestamptz,
    "CompletedUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_TenantProvisionings" PRIMARY KEY ("Id")
);

CREATE TABLE "tenant"."Tenants" (
    "Id" pg_catalog.varchar(64) NOT NULL,
    "Identifier" pg_catalog.text NOT NULL,
    "Name" pg_catalog.text NOT NULL,
    "ConnectionString" pg_catalog.text NOT NULL,
    "AdminEmail" pg_catalog.text NOT NULL,
    "IsActive" pg_catalog.bool NOT NULL,
    "ValidUpto" pg_catalog.timestamptz NOT NULL,
    "Issuer" pg_catalog.text,
    CONSTRAINT "PK_Tenants" PRIMARY KEY ("Id")
);

CREATE TABLE "tenant"."TenantProvisioningSteps" (
    "Id" pg_catalog.uuid NOT NULL,
    "ProvisioningId" pg_catalog.uuid NOT NULL,
    "Step" pg_catalog.int4 NOT NULL,
    "Status" pg_catalog.int4 NOT NULL,
    "Error" pg_catalog.text,
    "StartedUtc" pg_catalog.timestamptz,
    "CompletedUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_TenantProvisioningSteps" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_TenantProvisioningSteps_TenantProvisionings_ProvisioningId" FOREIGN KEY ("ProvisioningId") REFERENCES "tenant"."TenantProvisionings" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_TenantProvisioningSteps_ProvisioningId" ON "tenant"."TenantProvisioningSteps" USING btree ("ProvisioningId");

CREATE UNIQUE INDEX "IX_Tenants_Identifier" ON "tenant"."Tenants" USING btree ("Identifier");
