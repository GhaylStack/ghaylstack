CREATE SCHEMA IF NOT EXISTS "tickets";

CREATE TABLE "tickets"."Tickets" (
    "Id" pg_catalog.uuid NOT NULL,
    "Number" pg_catalog.varchar(32) NOT NULL,
    "Title" pg_catalog.varchar(160) NOT NULL,
    "Description" pg_catalog.varchar(4096),
    "Status" pg_catalog.varchar(32) NOT NULL,
    "Priority" pg_catalog.varchar(16) NOT NULL,
    "ReporterUserId" pg_catalog.uuid NOT NULL,
    "AssignedToUserId" pg_catalog.uuid,
    "ResolutionNote" pg_catalog.varchar(4096),
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    "ResolvedAtUtc" pg_catalog.timestamptz,
    "ClosedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_Tickets" PRIMARY KEY ("Id")
);

CREATE TABLE "tickets"."TicketComments" (
    "Id" pg_catalog.uuid NOT NULL,
    "TicketId" pg_catalog.uuid NOT NULL,
    "AuthorUserId" pg_catalog.uuid NOT NULL,
    "Body" pg_catalog.varchar(8192) NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_TicketComments" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_TicketComments_Tickets_TicketId" FOREIGN KEY ("TicketId") REFERENCES "tickets"."Tickets" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_TicketComments_TicketId" ON "tickets"."TicketComments" USING btree ("TicketId");

CREATE INDEX "IX_Tickets_AssignedToUserId" ON "tickets"."Tickets" USING btree ("AssignedToUserId");

CREATE UNIQUE INDEX "IX_Tickets_Number" ON "tickets"."Tickets" USING btree ("Number");

CREATE INDEX "IX_Tickets_ReporterUserId" ON "tickets"."Tickets" USING btree ("ReporterUserId");

CREATE INDEX "IX_Tickets_Status" ON "tickets"."Tickets" USING btree ("Status");
