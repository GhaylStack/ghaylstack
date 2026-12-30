DO $gs_fence$
BEGIN
    LOCK TABLE "notifications"."Notifications" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "notifications"."Notifications" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "notifications"."Notifications" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;
