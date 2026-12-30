DROP INDEX "chat"."UX_MessageReactions_Message_User_Emoji" RESTRICT;

DROP INDEX "chat"."IX_Channels_DirectKey" RESTRICT;

DROP INDEX "chat"."IX_Channels_Slug" RESTRICT;

DROP INDEX "chat"."IX_ChannelMembers_UserId_ChannelId" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."Messages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."Messages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."Messages" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."MessageReactions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."MessageReactions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."MessageReactions" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."MessageMentions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."MessageMentions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."MessageMentions" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."MessageAttachments" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."MessageAttachments" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."MessageAttachments" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."Channels" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."Channels" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."Channels" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."ChannelMembers" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."ChannelMembers" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "chat"."ChannelMembers" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

CREATE UNIQUE INDEX "UX_MessageReactions_Message_User_Emoji" ON "chat"."MessageReactions" USING btree ("MessageId", "UserId", "Emoji", "TenantId");

CREATE UNIQUE INDEX "IX_Channels_DirectKey" ON "chat"."Channels" USING btree ("DirectKey", "TenantId") WHERE "Type" = 0 AND "IsDeleted" = FALSE;

CREATE UNIQUE INDEX "IX_Channels_Slug" ON "chat"."Channels" USING btree ("Slug", "TenantId") WHERE "Slug" IS NOT NULL AND "IsDeleted" = FALSE;

CREATE UNIQUE INDEX "IX_ChannelMembers_UserId_ChannelId" ON "chat"."ChannelMembers" USING btree ("UserId", "ChannelId", "TenantId");
