DROP INDEX "tickets"."IX_Tickets_Number" RESTRICT;

ALTER TABLE "tickets"."Tickets" ADD COLUMN "DeletedBy" pg_catalog.varchar(64);

ALTER TABLE "tickets"."Tickets" ADD COLUMN "DeletedOnUtc" pg_catalog.timestamptz;

ALTER TABLE "tickets"."Tickets" ADD COLUMN "IsDeleted" pg_catalog.bool DEFAULT FALSE NOT NULL;

ALTER TABLE "tickets"."TicketComments" ADD COLUMN "DeletedBy" pg_catalog.varchar(64);

ALTER TABLE "tickets"."TicketComments" ADD COLUMN "DeletedOnUtc" pg_catalog.timestamptz;

ALTER TABLE "tickets"."TicketComments" ADD COLUMN "IsDeleted" pg_catalog.bool DEFAULT FALSE NOT NULL;

CREATE INDEX "IX_Tickets_IsDeleted" ON "tickets"."Tickets" USING btree ("IsDeleted");

CREATE UNIQUE INDEX "IX_Tickets_Number" ON "tickets"."Tickets" USING btree ("Number") WHERE "IsDeleted" = FALSE;

CREATE INDEX "IX_TicketComments_IsDeleted" ON "tickets"."TicketComments" USING btree ("IsDeleted");
