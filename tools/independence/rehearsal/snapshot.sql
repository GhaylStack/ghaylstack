-- This script runs only in a quiescent disposable database. Do not run it on live data.
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '45s';
SET LOCAL TIME ZONE 'UTC';
SET LOCAL search_path = pg_catalog;

-- Never identify an object by an OID. A logical restore allocates new OIDs.
SELECT json_build_array('engine', current_setting('server_version_num'), datlocprovider, datlocale,
                        datcollversion, pg_encoding_to_char(encoding))
FROM pg_database WHERE datname = current_database();

SELECT json_build_array('migration', "MigrationId") FROM public."__EFMigrationsHistory";

SELECT json_build_array('violation', 'invalid indexes', count(*)) FROM pg_index
WHERE NOT indisvalid OR NOT indisready;
SELECT json_build_array('violation', 'unvalidated constraints', count(*)) FROM pg_constraint
WHERE NOT convalidated AND connamespace NOT IN ('pg_catalog'::regnamespace, 'information_schema'::regnamespace);
SELECT json_build_array('violation', 'tenant role mismatch', count(*))
FROM identity."UserRoles" AS ur
LEFT JOIN identity."Users" AS u ON u."Id" = ur."UserId" AND u."TenantId" = ur."TenantId"
LEFT JOIN identity."Roles" AS r ON r."Id" = ur."RoleId" AND r."TenantId" = ur."TenantId"
WHERE u."Id" IS NULL OR r."Id" IS NULL;

SELECT json_build_array('ddl', 'column', n.nspname, c.relname, a.attname,
                        format_type(a.atttypid, a.atttypmod), a.attnotnull, a.attidentity,
                        a.attgenerated, pg_get_expr(d.adbin, d.adrelid), col.collname)
FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
JOIN pg_namespace n ON n.oid = c.relnamespace
LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
LEFT JOIN pg_collation col ON col.oid = a.attcollation
WHERE n.nspname !~ '^(pg_|information_schema$)' AND c.relkind IN ('r','p')
  AND a.attnum > 0 AND NOT a.attisdropped;

SELECT json_build_array('ddl', 'index', schemaname, tablename, indexname, indexdef)
FROM pg_indexes WHERE schemaname !~ '^(pg_|information_schema$)';
SELECT json_build_array('ddl', 'constraint', n.nspname, c.relname, k.conname, pg_get_constraintdef(k.oid))
FROM pg_constraint k JOIN pg_class c ON c.oid = k.conrelid
JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname !~ '^(pg_|information_schema$)';
SELECT json_build_array('ddl', 'extension', extname, extversion) FROM pg_extension;
SELECT json_build_array('ddl', 'sequence', to_jsonb(s) - 'last_value')
FROM pg_sequences AS s WHERE schemaname !~ '^(pg_|information_schema$)';

-- Quote identifiers as identifiers. Only row digests leave PostgreSQL.
-- Include empty relations, duplicate row multiplicity and the next-value state of sequences.
SELECT format($stmt$
    SELECT json_build_array('table', %L, count(*),
        coalesce(json_agg(encode(sha256(convert_to(to_jsonb(t)::text, 'UTF8')), 'hex')), '[]'::json))
    FROM ONLY %I.%I AS t
$stmt$, n.nspname || '.' || c.relname, n.nspname, c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind IN ('r','p') AND n.nspname !~ '^(pg_|information_schema$)'
\gexec
SELECT format($stmt$
    SELECT json_build_array('sequence', %L, last_value, is_called) FROM %I.%I
$stmt$, schemaname || '.' || sequencename, schemaname, sequencename)
FROM pg_sequences WHERE schemaname !~ '^(pg_|information_schema$)'
\gexec
COMMIT;
