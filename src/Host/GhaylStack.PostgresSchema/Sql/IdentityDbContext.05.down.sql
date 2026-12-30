DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."ImpersonationGrants" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."ImpersonationGrants" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."ImpersonationGrants" RESTRICT;
