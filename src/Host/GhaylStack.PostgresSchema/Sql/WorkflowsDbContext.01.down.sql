DO $gs_fence$
BEGIN
    LOCK TABLE "workflows"."Attachments" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "workflows"."Attachments" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "workflows"."Attachments" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "workflows"."Decisions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "workflows"."Decisions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "workflows"."Decisions" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "workflows"."Delegations" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "workflows"."Delegations" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "workflows"."Delegations" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "workflows"."Requests" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "workflows"."Requests" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "workflows"."Requests" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "workflows"."Definitions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "workflows"."Definitions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "workflows"."Definitions" RESTRICT;
