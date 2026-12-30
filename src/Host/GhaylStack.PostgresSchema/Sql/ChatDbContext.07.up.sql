DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."ChannelMembers" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."ChannelMembers" WHERE "IsMuted" IS DISTINCT FROM FALSE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."ChannelMembers" DROP COLUMN "IsMuted" RESTRICT;
