DROP INDEX "audit"."IX_AuditRecords_CorrelationId" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_PayloadJson_gin" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_Source_trgm" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_Tenant_EventType_OccurredAt" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_Tenant_OccurredAt" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_TraceId" RESTRICT;

DROP INDEX "audit"."IX_AuditRecords_UserName_trgm" RESTRICT;

DO $gs_shared_extension$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_extension WHERE extname = 'pg_trgm') THEN
        RAISE EXCEPTION 'Required shared search extension is missing';
    END IF;
END;
$gs_shared_extension$;

CREATE INDEX "IX_AuditRecords_EventType" ON "audit"."AuditRecords" USING btree ("EventType");

CREATE INDEX "IX_AuditRecords_OccurredAtUtc" ON "audit"."AuditRecords" USING btree ("OccurredAtUtc");

CREATE INDEX "IX_AuditRecords_TenantId" ON "audit"."AuditRecords" USING btree ("TenantId");
