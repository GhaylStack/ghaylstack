DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."RoleClaims" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."RoleClaims" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP INDEX "identity"."IX_RoleClaims_RoleId_ClaimType_ClaimValue" RESTRICT;

CREATE INDEX "IX_RoleClaims_RoleId" ON "identity"."RoleClaims" USING btree ("RoleId");
