CREATE SCHEMA IF NOT EXISTS "audit";

CREATE TABLE "audit"."AuditRecords" (
    "Id" pg_catalog.uuid NOT NULL,
    "OccurredAtUtc" pg_catalog.timestamptz NOT NULL,
    "ReceivedAtUtc" pg_catalog.timestamptz NOT NULL,
    "EventType" pg_catalog.int4 NOT NULL,
    "Severity" pg_catalog.int2 NOT NULL,
    "TenantId" pg_catalog.varchar(64) NOT NULL,
    "UserId" pg_catalog.text,
    "UserName" pg_catalog.text,
    "TraceId" pg_catalog.text,
    "SpanId" pg_catalog.text,
    "CorrelationId" pg_catalog.text,
    "RequestId" pg_catalog.text,
    "Source" pg_catalog.text,
    "Tags" pg_catalog.int8 NOT NULL,
    "PayloadJson" pg_catalog.jsonb NOT NULL,
    CONSTRAINT "PK_AuditRecords" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_AuditRecords_EventType" ON "audit"."AuditRecords" USING btree ("EventType");

CREATE INDEX "IX_AuditRecords_OccurredAtUtc" ON "audit"."AuditRecords" USING btree ("OccurredAtUtc");

CREATE INDEX "IX_AuditRecords_TenantId" ON "audit"."AuditRecords" USING btree ("TenantId");
