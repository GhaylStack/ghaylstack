ALTER TABLE "tickets"."Tickets" DROP CONSTRAINT "FK_Tickets_SlaPolicies_SlaPolicyId" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."SlaHistory" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."SlaHistory" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tickets"."SlaHistory" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."SlaPolicies" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."SlaPolicies" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tickets"."SlaPolicies" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."SlaTargets" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."SlaTargets" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "tickets"."SlaTargets" RESTRICT;

DROP INDEX "tickets"."IX_Tickets_SlaPolicyId" RESTRICT;

DROP INDEX "tickets"."IX_Tickets_SlaUnitId" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "tickets"."Tickets" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "tickets"."Tickets" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "Category" RESTRICT;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "SlaPolicyId" RESTRICT;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "SlaUnitId" RESTRICT;

ALTER TABLE "tickets"."Tickets" DROP COLUMN "SlaVersion" RESTRICT;
