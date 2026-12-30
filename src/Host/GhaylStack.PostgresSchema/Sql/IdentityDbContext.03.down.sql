DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."GroupRoles" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."GroupRoles" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."GroupRoles" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."UserGroups" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."UserGroups" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."UserGroups" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."Groups" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."Groups" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."Groups" RESTRICT;
