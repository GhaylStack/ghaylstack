CREATE SCHEMA IF NOT EXISTS "notifications";

CREATE TABLE "notifications"."Notifications" (
    "Id" pg_catalog.uuid NOT NULL,
    "UserId" pg_catalog.varchar(64) NOT NULL,
    "Type" pg_catalog.varchar(64) NOT NULL,
    "Title" pg_catalog.varchar(256) NOT NULL,
    "Body" pg_catalog.varchar(1024),
    "Link" pg_catalog.varchar(512),
    "Source" pg_catalog.varchar(64) NOT NULL,
    "MetadataJson" pg_catalog.jsonb NOT NULL,
    "ReadAtUtc" pg_catalog.timestamptz,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_Notifications" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_Notifications_User_Read_Created" ON "notifications"."Notifications" USING btree ("UserId", "ReadAtUtc", "CreatedAtUtc");
