DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."InvoiceLineItems" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."InvoiceLineItems" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."InvoiceLineItems" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Plans" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Plans" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."Plans" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Subscriptions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Subscriptions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."Subscriptions" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."UsageSnapshots" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."UsageSnapshots" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."UsageSnapshots" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Invoices" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Invoices" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."Invoices" RESTRICT;
