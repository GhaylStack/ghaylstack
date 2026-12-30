ALTER TABLE "framework"."OutboxMessages" ADD COLUMN "ClaimedBy" pg_catalog.varchar(128);

ALTER TABLE "framework"."OutboxMessages" ADD COLUMN "ClaimedUntilUtc" pg_catalog.timestamptz;

CREATE INDEX "IX_OutboxMessages_Pending" ON "framework"."OutboxMessages" USING btree ("IsDead", "ProcessedOnUtc", "ClaimedUntilUtc", "CreatedOnUtc");
