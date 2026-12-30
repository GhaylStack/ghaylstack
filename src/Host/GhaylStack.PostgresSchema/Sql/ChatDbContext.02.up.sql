CREATE TABLE "chat"."MessageMentions" (
    "Id" pg_catalog.uuid NOT NULL,
    "MessageId" pg_catalog.uuid NOT NULL,
    "MentionedUserId" pg_catalog.varchar(64) NOT NULL,
    "StartIndex" pg_catalog.int4 NOT NULL,
    "Length" pg_catalog.int4 NOT NULL,
    CONSTRAINT "PK_MessageMentions" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_MessageMentions_Messages_MessageId" FOREIGN KEY ("MessageId") REFERENCES "chat"."Messages" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_MessageMentions_MentionedUserId" ON "chat"."MessageMentions" USING btree ("MentionedUserId");

CREATE INDEX "IX_MessageMentions_MessageId" ON "chat"."MessageMentions" USING btree ("MessageId");
