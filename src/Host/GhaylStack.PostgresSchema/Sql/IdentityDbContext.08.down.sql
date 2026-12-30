DO $gs_queues$
BEGIN
    IF pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NULL AND
       pg_catalog.to_regclass('"framework"."InboxMessages"') IS NULL AND
       NOT EXISTS (SELECT FROM public."__EFMigrationsHistory"
                   WHERE "MigrationId" IN ('20260807062955_EventingSchema',
                                            '20260807073222_OutboxClaimLease')) THEN
        RETURN;
    END IF;
    LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM pg_catalog.pg_class
               WHERE oid IN ('"framework"."OutboxMessages"'::pg_catalog.regclass,
                             '"framework"."InboxMessages"'::pg_catalog.regclass)
                 AND (relkind <> 'r' OR relrowsecurity OR relispartition OR relhasrules)) OR
       EXISTS (SELECT FROM "framework"."OutboxMessages") OR
       EXISTS (SELECT FROM "framework"."InboxMessages") THEN
        RAISE EXCEPTION 'Cannot reconstruct retired Identity queues. Restore the verified backup.';
    END IF;
END;
$gs_queues$;

CREATE TABLE "identity"."InboxMessages" (
    "Id" pg_catalog.uuid NOT NULL,
    "HandlerName" pg_catalog.varchar(256) NOT NULL,
    "EventType" pg_catalog.varchar(512) NOT NULL,
    "ProcessedOnUtc" pg_catalog.timestamptz NOT NULL,
    "TenantId" pg_catalog.varchar(64),
    CONSTRAINT "PK_InboxMessages" PRIMARY KEY ("Id", "HandlerName")
);

CREATE TABLE "identity"."OutboxMessages" (
    "Id" pg_catalog.uuid NOT NULL,
    "CorrelationId" pg_catalog.varchar(128),
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "IsDead" pg_catalog.bool NOT NULL,
    "LastError" pg_catalog.text,
    "NextRetryAt" pg_catalog.timestamptz,
    "Payload" pg_catalog.text NOT NULL,
    "ProcessedOnUtc" pg_catalog.timestamptz,
    "RetryCount" pg_catalog.int4 NOT NULL,
    "TenantId" pg_catalog.varchar(64),
    "Type" pg_catalog.varchar(512) NOT NULL,
    CONSTRAINT "PK_OutboxMessages" PRIMARY KEY ("Id")
);
