DROP INDEX "tickets"."IX_Tickets_IsDeleted" RESTRICT;

DROP INDEX "tickets"."IX_Tickets_Number" RESTRICT;

DROP INDEX "tickets"."IX_TicketComments_IsDeleted" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."Tickets" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."Tickets" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "DeletedBy" RESTRICT;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "DeletedOnUtc" RESTRICT;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "IsDeleted" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."TicketComments" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."TicketComments" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "tickets"."TicketComments" DROP COLUMN "DeletedBy" RESTRICT;

ALTER TABLE "tickets"."TicketComments" DROP COLUMN "DeletedOnUtc" RESTRICT;

ALTER TABLE "tickets"."TicketComments" DROP COLUMN "IsDeleted" RESTRICT;

CREATE UNIQUE INDEX "IX_Tickets_Number" ON "tickets"."Tickets" USING btree ("Number");
