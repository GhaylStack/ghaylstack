ALTER TABLE "tickets"."Tickets" ADD COLUMN "Category" pg_catalog.varchar(80);

ALTER TABLE "tickets"."Tickets" ADD COLUMN "SlaPolicyId" pg_catalog.uuid;

ALTER TABLE "tickets"."Tickets" ADD COLUMN "SlaUnitId" pg_catalog.uuid;

ALTER TABLE "tickets"."Tickets" ADD COLUMN "SlaVersion" pg_catalog.int4;

CREATE TABLE "tickets"."SlaHistory" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "TicketId" pg_catalog.uuid NOT NULL,
    "Action" pg_catalog.text NOT NULL,
    "Target" pg_catalog.text,
    "AtUtc" pg_catalog.timestamptz NOT NULL,
    "ActorId" pg_catalog.uuid,
    "RecipientId" pg_catalog.uuid,
    CONSTRAINT "PK_SlaHistory" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_SlaHistory_Tickets_TicketId" FOREIGN KEY ("TicketId") REFERENCES "tickets"."Tickets" ("Id") ON DELETE CASCADE
);

CREATE TABLE "tickets"."SlaPolicies" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "Category" pg_catalog.varchar(80) NOT NULL,
    "Priority" pg_catalog.int4 NOT NULL,
    "Name" pg_catalog.varchar(160) NOT NULL,
    "Version" pg_catalog.int4 NOT NULL,
    "Current" pg_catalog.bool NOT NULL,
    "Active" pg_catalog.bool NOT NULL,
    "FirstResponseMinutes" pg_catalog.int4 NOT NULL,
    "ResolutionMinutes" pg_catalog.int4 NOT NULL,
    "UnitId" pg_catalog.uuid NOT NULL,
    "Escalate" pg_catalog.bool NOT NULL,
    "FallbackUserId" pg_catalog.uuid,
    "ChangedBy" pg_catalog.uuid NOT NULL,
    "ChangedAtUtc" pg_catalog.timestamptz NOT NULL,
    CONSTRAINT "PK_SlaPolicies" PRIMARY KEY ("Id")
);

CREATE TABLE "tickets"."SlaTargets" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "TicketId" pg_catalog.uuid NOT NULL,
    "Kind" pg_catalog.text NOT NULL,
    "DueAtUtc" pg_catalog.timestamptz NOT NULL,
    "ActualAtUtc" pg_catalog.timestamptz,
    "BreachedAtUtc" pg_catalog.timestamptz,
    "NextCheckAtUtc" pg_catalog.timestamptz,
    "Escalation" pg_catalog.text NOT NULL,
    "RecipientId" pg_catalog.uuid,
    CONSTRAINT "PK_SlaTargets" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_SlaTargets_Tickets_TicketId" FOREIGN KEY ("TicketId") REFERENCES "tickets"."Tickets" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_Tickets_SlaPolicyId" ON "tickets"."Tickets" USING btree ("SlaPolicyId");

CREATE INDEX "IX_Tickets_SlaUnitId" ON "tickets"."Tickets" USING btree ("SlaUnitId");

CREATE INDEX "IX_SlaHistory_TenantId_TicketId_AtUtc" ON "tickets"."SlaHistory" USING btree ("TenantId", "TicketId", "AtUtc");

CREATE INDEX "IX_SlaHistory_TicketId" ON "tickets"."SlaHistory" USING btree ("TicketId");

CREATE UNIQUE INDEX "IX_SlaPolicies_TenantId_Category_Priority" ON "tickets"."SlaPolicies" USING btree ("TenantId", "Category", "Priority") WHERE "Current" = TRUE;

CREATE UNIQUE INDEX "IX_SlaPolicies_TenantId_Category_Priority_Version" ON "tickets"."SlaPolicies" USING btree ("TenantId", "Category", "Priority", "Version");

CREATE INDEX "IX_SlaTargets_TenantId_NextCheckAtUtc" ON "tickets"."SlaTargets" USING btree ("TenantId", "NextCheckAtUtc");

CREATE UNIQUE INDEX "IX_SlaTargets_TenantId_TicketId_Kind" ON "tickets"."SlaTargets" USING btree ("TenantId", "TicketId", "Kind");

CREATE INDEX "IX_SlaTargets_TicketId" ON "tickets"."SlaTargets" USING btree ("TicketId");

ALTER TABLE "tickets"."Tickets" ADD CONSTRAINT "FK_Tickets_SlaPolicies_SlaPolicyId" FOREIGN KEY ("SlaPolicyId") REFERENCES "tickets"."SlaPolicies" ("Id") ON DELETE RESTRICT;
