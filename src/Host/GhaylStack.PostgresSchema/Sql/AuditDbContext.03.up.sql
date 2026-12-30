DROP INDEX "audit"."IX_AuditRecords_EventType" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_OccurredAtUtc" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_TenantId" RESTRICT;

CREATE EXTENSION IF NOT EXISTS "pg_trgm" WITH SCHEMA "public";

CREATE INDEX "IX_AuditRecords_CorrelationId" ON "audit"."AuditRecords" USING btree ("CorrelationId");

CREATE INDEX "IX_AuditRecords_PayloadJson_gin" ON "audit"."AuditRecords" USING gin ("PayloadJson" pg_catalog."jsonb_path_ops");

DO $gs_ddl_trgm$
DECLARE
    trgm_schema pg_catalog.name;
BEGIN
    SELECT n.nspname INTO STRICT trgm_schema
    FROM pg_catalog.pg_extension AS e
    JOIN pg_catalog.pg_namespace AS n ON n.oid = e.extnamespace
    WHERE e.extname = 'pg_trgm';
    EXECUTE pg_catalog.format(
        'CREATE INDEX "IX_AuditRecords_Source_trgm" ON "audit"."AuditRecords" USING gin ("Source" %I."gin_trgm_ops")',
        trgm_schema
    );
END;
$gs_ddl_trgm$;

CREATE INDEX "IX_AuditRecords_Tenant_EventType_OccurredAt" ON "audit"."AuditRecords" USING btree ("TenantId", "EventType", "OccurredAtUtc" DESC);

CREATE INDEX "IX_AuditRecords_Tenant_OccurredAt" ON "audit"."AuditRecords" USING btree ("TenantId", "OccurredAtUtc" DESC);

CREATE INDEX "IX_AuditRecords_TraceId" ON "audit"."AuditRecords" USING btree ("TraceId");

DO $gs_ddl_trgm$
DECLARE
    trgm_schema pg_catalog.name;
BEGIN
    SELECT n.nspname INTO STRICT trgm_schema
    FROM pg_catalog.pg_extension AS e
    JOIN pg_catalog.pg_namespace AS n ON n.oid = e.extnamespace
    WHERE e.extname = 'pg_trgm';
    EXECUTE pg_catalog.format(
        'CREATE INDEX "IX_AuditRecords_UserName_trgm" ON "audit"."AuditRecords" USING gin ("UserName" %I."gin_trgm_ops")',
        trgm_schema
    );
END;
$gs_ddl_trgm$;
