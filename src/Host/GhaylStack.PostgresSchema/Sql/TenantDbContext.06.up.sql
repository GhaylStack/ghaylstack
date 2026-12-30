CREATE TABLE "tenant"."TenantExpiryNotices" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "NoticeType" pg_catalog.varchar(32) NOT NULL,
    "ValidUptoUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_TenantExpiryNotices" PRIMARY KEY ("Id")
);

CREATE UNIQUE INDEX "ux_tenant_expiry_notices_tenant_type_validupto" ON "tenant"."TenantExpiryNotices" USING btree ("TenantId", "NoticeType", "ValidUptoUtc");
