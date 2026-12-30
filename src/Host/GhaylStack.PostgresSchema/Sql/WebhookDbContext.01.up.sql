CREATE SCHEMA IF NOT EXISTS "webhooks";

CREATE TABLE "webhooks"."Deliveries" (
    "Id" pg_catalog.uuid NOT NULL,
    "SubscriptionId" pg_catalog.uuid NOT NULL,
    "EventType" pg_catalog.varchar(256) NOT NULL,
    "PayloadJson" pg_catalog.text NOT NULL,
    "HttpStatusCode" pg_catalog.int4 NOT NULL,
    "Success" pg_catalog.bool NOT NULL,
    "AttemptCount" pg_catalog.int4 NOT NULL,
    "AttemptedAtUtc" pg_catalog.timestamptz NOT NULL,
    "ErrorMessage" pg_catalog.varchar(4096),
    CONSTRAINT "PK_Deliveries" PRIMARY KEY ("Id")
);

CREATE TABLE "webhooks"."Subscriptions" (
    "Id" pg_catalog.uuid NOT NULL,
    "Url" pg_catalog.varchar(2048) NOT NULL,
    "EventsCsv" pg_catalog.varchar(4096) NOT NULL,
    "SecretHash" pg_catalog.varchar(512),
    "IsActive" pg_catalog.bool NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_Subscriptions" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_Deliveries_AttemptedAtUtc" ON "webhooks"."Deliveries" USING btree ("AttemptedAtUtc");

CREATE INDEX "IX_Deliveries_SubscriptionId" ON "webhooks"."Deliveries" USING btree ("SubscriptionId");

CREATE INDEX "IX_Subscriptions_IsActive" ON "webhooks"."Subscriptions" USING btree ("IsActive");
