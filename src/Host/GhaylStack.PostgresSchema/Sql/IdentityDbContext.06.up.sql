DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."UserSessions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."UserSessions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "identity"."UserSessions" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."PasswordHistory" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."PasswordHistory" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "identity"."PasswordHistory" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;
