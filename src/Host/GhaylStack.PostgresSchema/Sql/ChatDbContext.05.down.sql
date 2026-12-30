DROP INDEX "chat"."IX_Messages_ChannelId_IsPinned" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."Messages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."Messages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."Messages" DROP COLUMN "IsPinned" RESTRICT;

ALTER TABLE "chat"."Messages" DROP COLUMN "PinnedAtUtc" RESTRICT;

ALTER TABLE "chat"."Messages" DROP COLUMN "PinnedByUserId" RESTRICT;
