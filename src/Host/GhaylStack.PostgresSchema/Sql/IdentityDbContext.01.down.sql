DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."InboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."InboxMessages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."InboxMessages" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."OutboxMessages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."OutboxMessages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."OutboxMessages" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."PasswordHistory" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."PasswordHistory" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."PasswordHistory" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."RoleClaims" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."RoleClaims" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."RoleClaims" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."UserClaims" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."UserClaims" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."UserClaims" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."UserLogins" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."UserLogins" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."UserLogins" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."UserRoles" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."UserRoles" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."UserRoles" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."UserTokens" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."UserTokens" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."UserTokens" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."Roles" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."Roles" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."Roles" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "identity"."Users" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "identity"."Users" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "identity"."Users" RESTRICT;
