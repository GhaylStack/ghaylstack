CREATE SCHEMA IF NOT EXISTS "billing";

CREATE TABLE "billing"."Invoices" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "InvoiceNumber" pg_catalog.varchar(64) NOT NULL,
    "PeriodYear" pg_catalog.int4 NOT NULL,
    "PeriodMonth" pg_catalog.int4 NOT NULL,
    "Currency" pg_catalog.varchar(8) NOT NULL,
    "SubtotalAmount" pg_catalog.numeric(18,4) NOT NULL,
    "Status" pg_catalog.int4 NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "IssuedAtUtc" pg_catalog.timestamptz,
    "DueAtUtc" pg_catalog.timestamptz,
    "PaidAtUtc" pg_catalog.timestamptz,
    "VoidedAtUtc" pg_catalog.timestamptz,
    "Notes" pg_catalog.varchar(2048),
    CONSTRAINT "PK_Invoices" PRIMARY KEY ("Id")
);

CREATE TABLE "billing"."Plans" (
    "Id" pg_catalog.uuid NOT NULL,
    "Key" pg_catalog.varchar(64) NOT NULL,
    "Name" pg_catalog.varchar(128) NOT NULL,
    "Currency" pg_catalog.varchar(8) NOT NULL,
    "MonthlyBasePrice" pg_catalog.numeric(18,4) NOT NULL,
    "IsActive" pg_catalog.bool NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    "OverageRates" pg_catalog.jsonb DEFAULT '{}'::pg_catalog.jsonb NOT NULL,
    CONSTRAINT "PK_Plans" PRIMARY KEY ("Id")
);

CREATE TABLE "billing"."Subscriptions" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "PlanId" pg_catalog.uuid NOT NULL,
    "StartUtc" pg_catalog.timestamptz NOT NULL,
    "EndUtc" pg_catalog.timestamptz,
    "Status" pg_catalog.int4 NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_Subscriptions" PRIMARY KEY ("Id")
);

CREATE TABLE "billing"."UsageSnapshots" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "PeriodYear" pg_catalog.int4 NOT NULL,
    "PeriodMonth" pg_catalog.int4 NOT NULL,
    "Resource" pg_catalog.int4 NOT NULL,
    "UsedUnits" pg_catalog.int8 NOT NULL,
    "LimitUnits" pg_catalog.int8 NOT NULL,
    "CapturedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_UsageSnapshots" PRIMARY KEY ("Id")
);

CREATE TABLE "billing"."InvoiceLineItems" (
    "Id" pg_catalog.uuid NOT NULL,
    "InvoiceId" pg_catalog.uuid NOT NULL,
    "Kind" pg_catalog.int4 NOT NULL,
    "Resource" pg_catalog.int4,
    "Description" pg_catalog.varchar(512) NOT NULL,
    "Quantity" pg_catalog.numeric(18,4) NOT NULL,
    "UnitPrice" pg_catalog.numeric(18,4) NOT NULL,
    "Amount" pg_catalog.numeric(18,4) NOT NULL,
    CONSTRAINT "PK_InvoiceLineItems" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_InvoiceLineItems_Invoices_InvoiceId" FOREIGN KEY ("InvoiceId") REFERENCES "billing"."Invoices" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_InvoiceLineItems_InvoiceId" ON "billing"."InvoiceLineItems" USING btree ("InvoiceId");

CREATE UNIQUE INDEX "IX_Invoices_InvoiceNumber" ON "billing"."Invoices" USING btree ("InvoiceNumber");

CREATE INDEX "IX_Invoices_Status" ON "billing"."Invoices" USING btree ("Status");

CREATE UNIQUE INDEX "ux_invoices_tenant_period" ON "billing"."Invoices" USING btree ("TenantId", "PeriodYear", "PeriodMonth");

CREATE UNIQUE INDEX "IX_Plans_Key" ON "billing"."Plans" USING btree ("Key");

CREATE INDEX "IX_Subscriptions_TenantId_Status" ON "billing"."Subscriptions" USING btree ("TenantId", "Status");

CREATE UNIQUE INDEX "ux_subscriptions_tenantid_active" ON "billing"."Subscriptions" USING btree ("TenantId") WHERE "Status" = 0;

CREATE UNIQUE INDEX "ux_usage_snapshots_tenant_period_resource" ON "billing"."UsageSnapshots" USING btree ("TenantId", "PeriodYear", "PeriodMonth", "Resource");
