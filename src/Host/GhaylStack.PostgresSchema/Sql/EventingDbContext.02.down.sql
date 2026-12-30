DROP INDEX "framework"."IX_OutboxMessages_Pending" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "framework"."OutboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "framework"."OutboxMessages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "framework"."OutboxMessages" DROP COLUMN "ClaimedBy" RESTRICT;

ALTER TABLE "framework"."OutboxMessages" DROP COLUMN "ClaimedUntilUtc" RESTRICT;
