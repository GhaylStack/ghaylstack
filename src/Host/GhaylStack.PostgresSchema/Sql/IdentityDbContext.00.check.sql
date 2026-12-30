DO $gs_shape$
BEGIN
  IF EXISTS (
    SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'identity' AND c.relname = ANY(ARRAY['GroupRoles','Groups','ImpersonationGrants','InboxMessages','OutboxMessages','PasswordHistory','RoleClaims','Roles','UserClaims','UserGroups','UserLogins','UserRoles','UserSessions','UserTokens','Users']::pg_catalog.name[])
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
