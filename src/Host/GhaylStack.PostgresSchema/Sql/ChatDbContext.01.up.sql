CREATE SCHEMA IF NOT EXISTS "chat";

CREATE TABLE "chat"."Channels" (
    "Id" pg_catalog.uuid NOT NULL,
    "Type" pg_catalog.int4 NOT NULL,
    "Name" pg_catalog.varchar(200),
    "Slug" pg_catalog.varchar(220),
    "Description" pg_catalog.varchar(2000),
    "IsPrivate" pg_catalog.bool NOT NULL,
    "DirectKey" pg_catalog.varchar(80),
    "CreatedByUserId" pg_catalog.varchar(64) NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    "LastMessageAtUtc" pg_catalog.timestamptz,
    "IsDeleted" pg_catalog.bool NOT NULL,
    "DeletedOnUtc" pg_catalog.timestamptz,
    "DeletedBy" pg_catalog.varchar(64),
    CONSTRAINT "PK_Channels" PRIMARY KEY ("Id")
);

CREATE TABLE "chat"."ChannelMembers" (
    "Id" pg_catalog.uuid NOT NULL,
    "ChannelId" pg_catalog.uuid NOT NULL,
    "UserId" pg_catalog.varchar(64) NOT NULL,
    "Role" pg_catalog.int4 NOT NULL,
    "JoinedAtUtc" pg_catalog.timestamptz NOT NULL,
    "LastReadMessageId" pg_catalog.uuid,
    "IsMuted" pg_catalog.bool NOT NULL,
    CONSTRAINT "PK_ChannelMembers" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_ChannelMembers_Channels_ChannelId" FOREIGN KEY ("ChannelId") REFERENCES "chat"."Channels" ("Id") ON DELETE CASCADE
);

CREATE TABLE "chat"."Messages" (
    "Id" pg_catalog.uuid NOT NULL,
    "ChannelId" pg_catalog.uuid NOT NULL,
    "AuthorUserId" pg_catalog.varchar(64) NOT NULL,
    "Body" pg_catalog.text,
    "ParentMessageId" pg_catalog.uuid,
    "ReplyCount" pg_catalog.int4 NOT NULL,
    "EditedAtUtc" pg_catalog.timestamptz,
    "DeletedAtUtc" pg_catalog.timestamptz,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_Messages" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Messages_Channels_ChannelId" FOREIGN KEY ("ChannelId") REFERENCES "chat"."Channels" ("Id") ON DELETE CASCADE
);

CREATE TABLE "chat"."MessageAttachments" (
    "Id" pg_catalog.uuid NOT NULL,
    "MessageId" pg_catalog.uuid NOT NULL,
    "FileAssetId" pg_catalog.uuid,
    "Url" pg_catalog.varchar(2048) NOT NULL,
    "ContentType" pg_catalog.varchar(255) NOT NULL,
    "OriginalFileName" pg_catalog.varchar(512) NOT NULL,
    "SizeBytes" pg_catalog.int8 NOT NULL,
    CONSTRAINT "PK_MessageAttachments" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_MessageAttachments_Messages_MessageId" FOREIGN KEY ("MessageId") REFERENCES "chat"."Messages" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_ChannelMembers_ChannelId" ON "chat"."ChannelMembers" USING btree ("ChannelId");

CREATE INDEX "IX_ChannelMembers_UserId" ON "chat"."ChannelMembers" USING btree ("UserId");

CREATE UNIQUE INDEX "IX_ChannelMembers_UserId_ChannelId" ON "chat"."ChannelMembers" USING btree ("UserId", "ChannelId");

CREATE UNIQUE INDEX "IX_Channels_DirectKey" ON "chat"."Channels" USING btree ("DirectKey") WHERE "Type" = 0 AND "IsDeleted" = FALSE;

CREATE INDEX "IX_Channels_IsDeleted" ON "chat"."Channels" USING btree ("IsDeleted");

CREATE UNIQUE INDEX "IX_Channels_Slug" ON "chat"."Channels" USING btree ("Slug") WHERE "Slug" IS NOT NULL AND "IsDeleted" = FALSE;

CREATE INDEX "IX_MessageAttachments_MessageId" ON "chat"."MessageAttachments" USING btree ("MessageId");

CREATE INDEX "IX_Messages_ChannelId_Id" ON "chat"."Messages" USING btree ("ChannelId", "Id" DESC);

CREATE INDEX "IX_Messages_ParentMessageId" ON "chat"."Messages" USING btree ("ParentMessageId") WHERE "ParentMessageId" IS NOT NULL;
