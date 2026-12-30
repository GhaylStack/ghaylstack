DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."ChannelMembers" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."ChannelMembers" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "chat"."ChannelMembers" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."MessageAttachments" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."MessageAttachments" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "chat"."MessageAttachments" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."Messages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."Messages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "chat"."Messages" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."Channels" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."Channels" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "chat"."Channels" RESTRICT;
