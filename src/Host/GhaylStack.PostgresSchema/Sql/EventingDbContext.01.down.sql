DO $gs_fence$
BEGIN
    LOCK TABLE "framework"."InboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "framework"."InboxMessages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "framework"."InboxMessages" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "framework"."OutboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "framework"."OutboxMessages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "framework"."OutboxMessages" RESTRICT;
