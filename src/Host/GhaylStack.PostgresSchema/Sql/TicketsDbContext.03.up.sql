DROP INDEX "tickets"."IX_Tickets_Number" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."Tickets" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."Tickets" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "tickets"."Tickets" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."TicketComments" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."TicketComments" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "tickets"."TicketComments" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

CREATE UNIQUE INDEX "IX_Tickets_Number" ON "tickets"."Tickets" USING btree ("Number", "TenantId") WHERE "IsDeleted" = FALSE;
