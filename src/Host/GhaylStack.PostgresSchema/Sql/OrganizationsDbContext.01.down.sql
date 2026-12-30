DO $gs_fence$
BEGIN
    LOCK TABLE "organizations"."Grants" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "organizations"."Grants" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "organizations"."Grants" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "organizations"."History" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "organizations"."History" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "organizations"."History" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "organizations"."Memberships" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "organizations"."Memberships" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "organizations"."Memberships" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "organizations"."Units" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "organizations"."Units" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "organizations"."Units" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "organizations"."UnitTypes" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "organizations"."UnitTypes" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "organizations"."UnitTypes" RESTRICT;
