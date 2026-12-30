ALTER TABLE "chat"."Messages" ADD COLUMN "IsPinned" pg_catalog.bool DEFAULT FALSE NOT NULL;

ALTER TABLE "chat"."Messages" ADD COLUMN "PinnedAtUtc" pg_catalog.timestamptz;

ALTER TABLE "chat"."Messages" ADD COLUMN "PinnedByUserId" pg_catalog.varchar(64);

CREATE INDEX "IX_Messages_ChannelId_IsPinned" ON "chat"."Messages" USING btree ("ChannelId", "IsPinned") WHERE "IsPinned" = TRUE;
