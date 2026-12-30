DROP INDEX "billing"."ux_invoices_tenant_period_purpose" RESTRICT;

CREATE TABLE "billing"."TopupRequests" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "Amount" pg_catalog.numeric(18,4) NOT NULL,
    "Currency" pg_catalog.varchar(8) NOT NULL,
    "Note" pg_catalog.varchar(512),
    "Status" pg_catalog.int4 NOT NULL,
    "InvoiceId" pg_catalog.uuid,
    "RequestedBy" pg_catalog.varchar(64),
    "DecisionNote" pg_catalog.varchar(512),
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "DecidedAtUtc" pg_catalog.timestamptz,
    "CompletedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_TopupRequests" PRIMARY KEY ("Id")
);

CREATE TABLE "billing"."Wallets" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "Currency" pg_catalog.varchar(8) NOT NULL,
    "Balance" pg_catalog.numeric(18,4) NOT NULL,
    "Status" pg_catalog.int4 NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_Wallets" PRIMARY KEY ("Id")
);

CREATE TABLE "billing"."WalletTransactions" (
    "Id" pg_catalog.uuid NOT NULL,
    "WalletId" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "Amount" pg_catalog.numeric(18,4) NOT NULL,
    "Kind" pg_catalog.int4 NOT NULL,
    "Description" pg_catalog.varchar(256) NOT NULL,
    "ReferenceId" pg_catalog.varchar(128),
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_WalletTransactions" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_WalletTransactions_Wallets_WalletId" FOREIGN KEY ("WalletId") REFERENCES "billing"."Wallets" ("Id") ON DELETE CASCADE
);

CREATE UNIQUE INDEX "ux_invoices_tenant_period_purpose" ON "billing"."Invoices" USING btree ("TenantId", "PeriodYear", "PeriodMonth", "Purpose") WHERE "Purpose" <> 2;

CREATE INDEX "IX_TopupRequests_InvoiceId" ON "billing"."TopupRequests" USING btree ("InvoiceId");

CREATE INDEX "IX_TopupRequests_TenantId_Status" ON "billing"."TopupRequests" USING btree ("TenantId", "Status");

CREATE UNIQUE INDEX "ux_wallets_tenantid" ON "billing"."Wallets" USING btree ("TenantId");

CREATE INDEX "IX_WalletTransactions_TenantId" ON "billing"."WalletTransactions" USING btree ("TenantId");

CREATE INDEX "IX_WalletTransactions_WalletId_CreatedAtUtc" ON "billing"."WalletTransactions" USING btree ("WalletId", "CreatedAtUtc");
