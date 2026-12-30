DO $gs_fence$
BEGIN
    LOCK TABLE "webhooks"."Subscriptions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "webhooks"."Subscriptions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "webhooks"."Subscriptions" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "webhooks"."Deliveries" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "webhooks"."Deliveries" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "webhooks"."Deliveries" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;
