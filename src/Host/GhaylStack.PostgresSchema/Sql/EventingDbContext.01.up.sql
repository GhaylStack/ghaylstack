CREATE SCHEMA IF NOT EXISTS "framework";

CREATE TABLE "framework"."InboxMessages" (
    "Id" pg_catalog.uuid NOT NULL,
    "HandlerName" pg_catalog.varchar(256) NOT NULL,
    "EventType" pg_catalog.varchar(512) NOT NULL,
    "ProcessedOnUtc" pg_catalog.timestamptz NOT NULL,
    "TenantId" pg_catalog.varchar(64),
    CONSTRAINT "PK_InboxMessages" PRIMARY KEY ("Id", "HandlerName")
);

CREATE TABLE "framework"."OutboxMessages" (
    "Id" pg_catalog.uuid NOT NULL,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "Type" pg_catalog.varchar(512) NOT NULL,
    "Payload" pg_catalog.text NOT NULL,
    "TenantId" pg_catalog.varchar(64),
    "CorrelationId" pg_catalog.varchar(128),
    "ProcessedOnUtc" pg_catalog.timestamptz,
    "RetryCount" pg_catalog.int4 NOT NULL,
    "LastError" pg_catalog.text,
    "IsDead" pg_catalog.bool NOT NULL,
    "NextRetryAt" pg_catalog.timestamptz,
    CONSTRAINT "PK_OutboxMessages" PRIMARY KEY ("Id")
);
