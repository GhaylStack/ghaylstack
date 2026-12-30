CREATE TABLE "chat"."MessageReactions" (
    "Id" pg_catalog.uuid NOT NULL,
    "MessageId" pg_catalog.uuid NOT NULL,
    "UserId" pg_catalog.varchar(64) NOT NULL,
    "Emoji" pg_catalog.varchar(64) NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_MessageReactions" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_MessageReactions_Messages_MessageId" FOREIGN KEY ("MessageId") REFERENCES "chat"."Messages" ("Id") ON DELETE CASCADE
);

CREATE UNIQUE INDEX "UX_MessageReactions_Message_User_Emoji" ON "chat"."MessageReactions" USING btree ("MessageId", "UserId", "Emoji");
