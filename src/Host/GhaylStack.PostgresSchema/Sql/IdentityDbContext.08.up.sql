DO $gs_eventing$
DECLARE
    created boolean;
    leased boolean;
BEGIN
    LOCK TABLE public."__EFMigrationsHistory" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    SELECT EXISTS (SELECT FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20260807062955_EventingSchema'),
           EXISTS (SELECT FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20260807073222_OutboxClaimLease')
    INTO created, leased;
    IF created THEN
        IF pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NULL OR
           pg_catalog.to_regclass('"framework"."InboxMessages"') IS NULL THEN
            RAISE EXCEPTION 'Identity retirement requires consistent local Eventing stores';
        END IF;
        LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages"
            IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    ELSIF leased THEN
        RAISE EXCEPTION 'Missing Eventing predecessor';
    END IF;
    IF leased THEN
        EXECUTE $gs_validate$DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'framework' AND c.relname = ANY(ARRAY['InboxMessages','OutboxMessages']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","InboxMessages",true],["c","InboxMessages",1,"Id","uuid",false,"","",null,true],["c","InboxMessages",2,"HandlerName","character varying(256)",false,"","",null,true],["c","InboxMessages",3,"EventType","character varying(512)",false,"","",null,true],["c","InboxMessages",4,"ProcessedOnUtc","timestamp with time zone",false,"","",null,true],["c","InboxMessages",5,"TenantId","character varying(64)",true,"","",null,true],["k","InboxMessages","PK_InboxMessages","p",["Id","HandlerName"],null,true],["i","InboxMessages","PK_InboxMessages","btree",true,true,[["Id",0,"default"],["HandlerName",0,"default"]],null,true],["t","OutboxMessages",true],["c","OutboxMessages",1,"Id","uuid",false,"","",null,true],["c","OutboxMessages",2,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","OutboxMessages",3,"Type","character varying(512)",false,"","",null,true],["c","OutboxMessages",4,"Payload","text",false,"","",null,true],["c","OutboxMessages",5,"TenantId","character varying(64)",true,"","",null,true],["c","OutboxMessages",6,"CorrelationId","character varying(128)",true,"","",null,true],["c","OutboxMessages",7,"ProcessedOnUtc","timestamp with time zone",true,"","",null,true],["c","OutboxMessages",8,"RetryCount","integer",false,"","",null,true],["c","OutboxMessages",9,"LastError","text",true,"","",null,true],["c","OutboxMessages",10,"IsDead","boolean",false,"","",null,true],["c","OutboxMessages",11,"NextRetryAt","timestamp with time zone",true,"","",null,true],["c","OutboxMessages",12,"ClaimedBy","character varying(128)",true,"","",null,true],["c","OutboxMessages",13,"ClaimedUntilUtc","timestamp with time zone",true,"","",null,true],["k","OutboxMessages","PK_OutboxMessages","p",["Id"],null,true],["i","OutboxMessages","PK_OutboxMessages","btree",true,true,[["Id",0,"default"]],null,true],["i","OutboxMessages","IX_OutboxMessages_Pending","btree",false,false,[["IsDead",0,"default"],["ProcessedOnUtc",0,"default"],["ClaimedUntilUtc",0,"default"],["CreatedOnUtc",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
    ), actual(fact) AS (
    SELECT pg_catalog.jsonb_build_array('t', m.relname,
      m.relkind = 'r' AND m.relpersistence = 'p' AND NOT m.relispartition AND
      NOT m.relrowsecurity AND NOT m.relforcerowsecurity AND NOT m.relhasrules AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_trigger t
                  WHERE t.tgrelid = m.oid AND NOT t.tgisinternal) AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_inherits h
                  WHERE h.inhrelid = m.oid OR h.inhparent = m.oid))
    FROM managed m
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('c', m.relname,
      pg_catalog.row_number() OVER (PARTITION BY m.oid ORDER BY a.attnum),
      a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
      a.attidentity::pg_catalog.text, a.attgenerated::pg_catalog.text,
      pg_catalog.pg_get_expr(d.adbin, d.adrelid),
      t.typnamespace = 'pg_catalog'::pg_catalog.regnamespace AND a.attcollation = t.typcollation
      AND (a.attidentity = '' OR 1 = (
        SELECT pg_catalog.count(*) FROM pg_catalog.pg_depend b
        JOIN pg_catalog.pg_class s ON s.oid = b.objid
        JOIN pg_catalog.pg_sequence q ON q.seqrelid = s.oid
        WHERE b.refobjid = m.oid AND b.refobjsubid = a.attnum AND b.deptype = 'i'
          AND b.classid = 'pg_catalog.pg_class'::pg_catalog.regclass AND b.refclassid = b.classid
          AND s.relkind = 'S' AND s.relnamespace = m.relnamespace AND s.relowner = m.relowner
          AND q.seqtypid = a.atttypid)))
    FROM managed m
    JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid
    JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
    LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = m.oid AND d.adnum = a.attnum
    WHERE a.attnum > 0 AND NOT a.attisdropped
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('k', m.relname, k.conname, k.contype::pg_catalog.text,
      ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.conkey) WITH ORDINALITY AS v(num, pos)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = v.num ORDER BY v.pos),
      CASE WHEN k.contype = 'f' THEN pg_catalog.jsonb_build_array(n.nspname, r.relname,
        ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.confkey) WITH ORDINALITY AS v(num, pos)
              JOIN pg_catalog.pg_attribute a ON a.attrelid = r.oid AND a.attnum = v.num ORDER BY v.pos),
        k.confdeltype::pg_catalog.text) END,
      k.convalidated AND k.conenforced AND NOT k.condeferrable AND NOT k.condeferred AND
      CASE WHEN k.contype = 'f' THEN k.confupdtype = 'a' AND k.confmatchtype = 's'
           ELSE support.relname = k.conname END)
    FROM managed m
    JOIN pg_catalog.pg_constraint k ON k.conrelid = m.oid
    LEFT JOIN pg_catalog.pg_class support ON support.oid = k.conindid
    LEFT JOIN pg_catalog.pg_class r ON r.oid = k.confrelid
    LEFT JOIN pg_catalog.pg_namespace n ON n.oid = r.relnamespace
    WHERE k.contype <> 'n' OR NOT k.conenforced OR NOT k.convalidated
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('i', m.relname, x.relname, am.amname,
      i.indisunique, i.indisprimary,
      ARRAY(SELECT pg_catalog.jsonb_build_array(a.attname, i.indoption[p],
              CASE WHEN i.indcollation[p] <> a.attcollation THEN NULL
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND am.amname = 'btree'
                        AND oc.opcdefault THEN 'default'::pg_catalog.text
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND oc.opcname <> 'gin_trgm_ops'
                        THEN oc.opcname::pg_catalog.text
                   WHEN oc.opcname = 'gin_trgm_ops' AND EXISTS (
                     SELECT FROM pg_catalog.pg_depend d
                     JOIN pg_catalog.pg_extension e ON e.oid = d.refobjid
                     WHERE d.classid = 'pg_catalog.pg_opclass'::pg_catalog.regclass AND d.objid = oc.oid
                       AND d.refclassid = 'pg_catalog.pg_extension'::pg_catalog.regclass
                       AND d.deptype = 'e' AND e.extname = 'pg_trgm' AND e.extnamespace = oc.opcnamespace)
                        THEN oc.opcname::pg_catalog.text END)
            FROM pg_catalog.generate_series(0, i.indnkeyatts - 1) AS g(p)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = i.indkey[p]
            JOIN pg_catalog.pg_opclass oc ON oc.oid = i.indclass[p] ORDER BY p),
      pg_catalog.pg_get_expr(i.indpred, i.indrelid),
      i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND NOT i.indisexclusion
      AND NOT i.indnullsnotdistinct AND i.indnatts = i.indnkeyatts AND i.indexprs IS NULL
      AND x.relkind = 'i' AND x.relnamespace = m.relnamespace)
    FROM managed m
    JOIN pg_catalog.pg_index i ON i.indrelid = m.oid
    JOIN pg_catalog.pg_class x ON x.oid = i.indexrelid
    JOIN pg_catalog.pg_am am ON am.oid = x.relam
    )
    (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)
    UNION ALL
    (SELECT fact FROM actual EXCEPT ALL SELECT fact FROM expected)
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
$gs_validate$;
    ELSIF created THEN
        EXECUTE $gs_validate$DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'framework' AND c.relname = ANY(ARRAY['InboxMessages','OutboxMessages']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","InboxMessages",true],["c","InboxMessages",1,"Id","uuid",false,"","",null,true],["c","InboxMessages",2,"HandlerName","character varying(256)",false,"","",null,true],["c","InboxMessages",3,"EventType","character varying(512)",false,"","",null,true],["c","InboxMessages",4,"ProcessedOnUtc","timestamp with time zone",false,"","",null,true],["c","InboxMessages",5,"TenantId","character varying(64)",true,"","",null,true],["k","InboxMessages","PK_InboxMessages","p",["Id","HandlerName"],null,true],["i","InboxMessages","PK_InboxMessages","btree",true,true,[["Id",0,"default"],["HandlerName",0,"default"]],null,true],["t","OutboxMessages",true],["c","OutboxMessages",1,"Id","uuid",false,"","",null,true],["c","OutboxMessages",2,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","OutboxMessages",3,"Type","character varying(512)",false,"","",null,true],["c","OutboxMessages",4,"Payload","text",false,"","",null,true],["c","OutboxMessages",5,"TenantId","character varying(64)",true,"","",null,true],["c","OutboxMessages",6,"CorrelationId","character varying(128)",true,"","",null,true],["c","OutboxMessages",7,"ProcessedOnUtc","timestamp with time zone",true,"","",null,true],["c","OutboxMessages",8,"RetryCount","integer",false,"","",null,true],["c","OutboxMessages",9,"LastError","text",true,"","",null,true],["c","OutboxMessages",10,"IsDead","boolean",false,"","",null,true],["c","OutboxMessages",11,"NextRetryAt","timestamp with time zone",true,"","",null,true],["k","OutboxMessages","PK_OutboxMessages","p",["Id"],null,true],["i","OutboxMessages","PK_OutboxMessages","btree",true,true,[["Id",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
    ), actual(fact) AS (
    SELECT pg_catalog.jsonb_build_array('t', m.relname,
      m.relkind = 'r' AND m.relpersistence = 'p' AND NOT m.relispartition AND
      NOT m.relrowsecurity AND NOT m.relforcerowsecurity AND NOT m.relhasrules AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_trigger t
                  WHERE t.tgrelid = m.oid AND NOT t.tgisinternal) AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_inherits h
                  WHERE h.inhrelid = m.oid OR h.inhparent = m.oid))
    FROM managed m
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('c', m.relname,
      pg_catalog.row_number() OVER (PARTITION BY m.oid ORDER BY a.attnum),
      a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
      a.attidentity::pg_catalog.text, a.attgenerated::pg_catalog.text,
      pg_catalog.pg_get_expr(d.adbin, d.adrelid),
      t.typnamespace = 'pg_catalog'::pg_catalog.regnamespace AND a.attcollation = t.typcollation
      AND (a.attidentity = '' OR 1 = (
        SELECT pg_catalog.count(*) FROM pg_catalog.pg_depend b
        JOIN pg_catalog.pg_class s ON s.oid = b.objid
        JOIN pg_catalog.pg_sequence q ON q.seqrelid = s.oid
        WHERE b.refobjid = m.oid AND b.refobjsubid = a.attnum AND b.deptype = 'i'
          AND b.classid = 'pg_catalog.pg_class'::pg_catalog.regclass AND b.refclassid = b.classid
          AND s.relkind = 'S' AND s.relnamespace = m.relnamespace AND s.relowner = m.relowner
          AND q.seqtypid = a.atttypid)))
    FROM managed m
    JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid
    JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
    LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = m.oid AND d.adnum = a.attnum
    WHERE a.attnum > 0 AND NOT a.attisdropped
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('k', m.relname, k.conname, k.contype::pg_catalog.text,
      ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.conkey) WITH ORDINALITY AS v(num, pos)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = v.num ORDER BY v.pos),
      CASE WHEN k.contype = 'f' THEN pg_catalog.jsonb_build_array(n.nspname, r.relname,
        ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.confkey) WITH ORDINALITY AS v(num, pos)
              JOIN pg_catalog.pg_attribute a ON a.attrelid = r.oid AND a.attnum = v.num ORDER BY v.pos),
        k.confdeltype::pg_catalog.text) END,
      k.convalidated AND k.conenforced AND NOT k.condeferrable AND NOT k.condeferred AND
      CASE WHEN k.contype = 'f' THEN k.confupdtype = 'a' AND k.confmatchtype = 's'
           ELSE support.relname = k.conname END)
    FROM managed m
    JOIN pg_catalog.pg_constraint k ON k.conrelid = m.oid
    LEFT JOIN pg_catalog.pg_class support ON support.oid = k.conindid
    LEFT JOIN pg_catalog.pg_class r ON r.oid = k.confrelid
    LEFT JOIN pg_catalog.pg_namespace n ON n.oid = r.relnamespace
    WHERE k.contype <> 'n' OR NOT k.conenforced OR NOT k.convalidated
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('i', m.relname, x.relname, am.amname,
      i.indisunique, i.indisprimary,
      ARRAY(SELECT pg_catalog.jsonb_build_array(a.attname, i.indoption[p],
              CASE WHEN i.indcollation[p] <> a.attcollation THEN NULL
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND am.amname = 'btree'
                        AND oc.opcdefault THEN 'default'::pg_catalog.text
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND oc.opcname <> 'gin_trgm_ops'
                        THEN oc.opcname::pg_catalog.text
                   WHEN oc.opcname = 'gin_trgm_ops' AND EXISTS (
                     SELECT FROM pg_catalog.pg_depend d
                     JOIN pg_catalog.pg_extension e ON e.oid = d.refobjid
                     WHERE d.classid = 'pg_catalog.pg_opclass'::pg_catalog.regclass AND d.objid = oc.oid
                       AND d.refclassid = 'pg_catalog.pg_extension'::pg_catalog.regclass
                       AND d.deptype = 'e' AND e.extname = 'pg_trgm' AND e.extnamespace = oc.opcnamespace)
                        THEN oc.opcname::pg_catalog.text END)
            FROM pg_catalog.generate_series(0, i.indnkeyatts - 1) AS g(p)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = i.indkey[p]
            JOIN pg_catalog.pg_opclass oc ON oc.oid = i.indclass[p] ORDER BY p),
      pg_catalog.pg_get_expr(i.indpred, i.indrelid),
      i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND NOT i.indisexclusion
      AND NOT i.indnullsnotdistinct AND i.indnatts = i.indnkeyatts AND i.indexprs IS NULL
      AND x.relkind = 'i' AND x.relnamespace = m.relnamespace)
    FROM managed m
    JOIN pg_catalog.pg_index i ON i.indrelid = m.oid
    JOIN pg_catalog.pg_class x ON x.oid = i.indexrelid
    JOIN pg_catalog.pg_am am ON am.oid = x.relam
    )
    (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)
    UNION ALL
    (SELECT fact FROM actual EXCEPT ALL SELECT fact FROM expected)
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
$gs_validate$;
    ELSE
        EXECUTE $gs_validate$DO $gs_shape$
BEGIN
  IF EXISTS (
    SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'framework' AND c.relname = ANY(ARRAY['InboxMessages','OutboxMessages']::pg_catalog.name[])
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
$gs_validate$;
    END IF;
END;
$gs_eventing$;

DO $gs_transfer$
DECLARE
    has_eventing boolean;
    has_lease boolean;
    outbox_present boolean;
    inbox_present boolean;
    sources_empty boolean;
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "public"."__EFMigrationsHistory", "identity"."OutboxMessages", "identity"."InboxMessages" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"public"."__EFMigrationsHistory"'::pg_catalog.regclass, ARRAY['MigrationId']),
        ('"identity"."OutboxMessages"'::pg_catalog.regclass, ARRAY['Id']),
        ('"identity"."InboxMessages"'::pg_catalog.regclass, ARRAY['Id', 'HandlerName'])) AS required(rel, pk)
        JOIN pg_catalog.pg_class AS r ON r.oid = required.rel
        WHERE r.relkind <> 'r' OR r.relpersistence <> 'p' OR r.relrowsecurity
           OR r.relispartition OR r.relhassubclass OR r.relhasrules
           OR EXISTS (
                SELECT 1 FROM pg_catalog.pg_trigger AS tr
                WHERE tr.tgrelid = r.oid AND NOT tr.tgisinternal
           )
           OR NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indrelid = r.oid AND ix.indisprimary AND ix.indisvalid
                  AND ix.indisready AND ix.indislive AND ix.indimmediate
                  AND required.pk = ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = r.oid AND a.attnum = k.num
                      WHERE k.pos <= ix.indnkeyatts
                      ORDER BY k.pos
                  )
           )
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected table visibility, behavior or primary key',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    SELECT EXISTS (SELECT 1 FROM "public"."__EFMigrationsHistory"
                   WHERE "MigrationId" COLLATE pg_catalog."C" = '20260807062955_EventingSchema'),
           EXISTS (SELECT 1 FROM "public"."__EFMigrationsHistory"
                   WHERE "MigrationId" COLLATE pg_catalog."C" = '20260807073222_OutboxClaimLease')
    INTO has_eventing, has_lease;
    outbox_present := pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NOT NULL;
    inbox_present := pg_catalog.to_regclass('"framework"."InboxMessages"') IS NOT NULL;
    sources_empty := NOT EXISTS (SELECT 1 FROM "identity"."OutboxMessages")
                 AND NOT EXISTS (SELECT 1 FROM "identity"."InboxMessages");
    IF NOT has_eventing AND NOT has_lease AND NOT outbox_present AND NOT inbox_present
       AND pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"') IS NULL
       AND sources_empty THEN
        RETURN;
    END IF;
    IF NOT has_eventing OR NOT outbox_present OR NOT inbox_present THEN
        RAISE EXCEPTION USING MESSAGE = 'Identity retirement requires consistent local Eventing stores',
            HINT = 'Verify both source archives and apply Eventing on this same database before retrying.';
    END IF;
    LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"framework"."OutboxMessages"'::pg_catalog.regclass, ARRAY['Id']),
        ('"framework"."InboxMessages"'::pg_catalog.regclass, ARRAY['Id', 'HandlerName'])) AS required(rel, pk)
        JOIN pg_catalog.pg_class AS r ON r.oid = required.rel
        WHERE r.relkind <> 'r' OR r.relpersistence <> 'p' OR r.relrowsecurity
           OR r.relispartition OR r.relhassubclass OR r.relhasrules
           OR EXISTS (
                SELECT 1 FROM pg_catalog.pg_trigger AS tr
                WHERE tr.tgrelid = r.oid AND NOT tr.tgisinternal
           )
           OR NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indrelid = r.oid AND ix.indisprimary AND ix.indisvalid
                  AND ix.indisready AND ix.indislive AND ix.indimmediate
                  AND required.pk = ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = r.oid AND a.attnum = k.num
                      WHERE k.pos <= ix.indnkeyatts
                      ORDER BY k.pos
                  )
           )
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected table visibility, behavior or primary key',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        WITH expected AS (
            SELECT r.rel, field.name, field.kind, field.required
            FROM (VALUES
                ('"identity"."OutboxMessages"'::pg_catalog.regclass, FALSE),
                ('"framework"."OutboxMessages"'::pg_catalog.regclass, has_lease)
            ) AS r(rel, leased)
            CROSS JOIN (VALUES
                    ('Id', 'uuid', TRUE, FALSE),
                    ('CreatedOnUtc', 'timestamp with time zone', TRUE, FALSE),
                    ('Type', 'character varying(512)', TRUE, FALSE),
                    ('Payload', 'text', TRUE, FALSE),
                    ('TenantId', 'character varying(64)', FALSE, FALSE),
                    ('CorrelationId', 'character varying(128)', FALSE, FALSE),
                    ('ProcessedOnUtc', 'timestamp with time zone', FALSE, FALSE),
                    ('RetryCount', 'integer', TRUE, FALSE),
                    ('LastError', 'text', FALSE, FALSE),
                    ('IsDead', 'boolean', TRUE, FALSE),
                    ('NextRetryAt', 'timestamp with time zone', FALSE, FALSE),
                    ('ClaimedBy', 'character varying(128)', FALSE, TRUE),
                    ('ClaimedUntilUtc', 'timestamp with time zone', FALSE, TRUE)
            ) AS field(name, kind, required, lease_only)
            WHERE NOT field.lease_only OR r.leased
            UNION ALL
            SELECT r.rel, field.name, field.kind, field.required
            FROM (VALUES
                ('"identity"."InboxMessages"'::pg_catalog.regclass, FALSE),
                ('"framework"."InboxMessages"'::pg_catalog.regclass, has_lease)
            ) AS r(rel, leased)
            CROSS JOIN (VALUES
                    ('Id', 'uuid', TRUE, FALSE),
                    ('EventType', 'character varying(512)', TRUE, FALSE),
                    ('HandlerName', 'character varying(256)', TRUE, FALSE),
                    ('ProcessedOnUtc', 'timestamp with time zone', TRUE, FALSE),
                    ('TenantId', 'character varying(64)', FALSE, FALSE)
            ) AS field(name, kind, required, lease_only)
            WHERE NOT field.lease_only OR r.leased
        ), actual AS (
            SELECT a.attrelid, a.attname, a.attnotnull, a.atthasdef,
                   a.attgenerated, a.attidentity,
                   pg_catalog.format_type(a.atttypid, a.atttypmod) AS kind
            FROM pg_catalog.pg_attribute AS a
            WHERE a.attrelid IN (SELECT rel FROM expected)
              AND a.attnum > 0 AND NOT a.attisdropped
        )
        SELECT 1 FROM expected AS e
        FULL JOIN actual AS a ON e.rel = a.attrelid AND e.name COLLATE pg_catalog."C" = a.attname::pg_catalog.text
        WHERE e.rel IS NULL OR a.attrelid IS NULL OR e.kind COLLATE pg_catalog."C" <> a.kind
           OR e.required <> a.attnotnull OR a.atthasdef
           OR a.attgenerated <> '' OR a.attidentity <> ''
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unrecognized Identity or Eventing message columns',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        SELECT 1
        WHERE has_lease IS DISTINCT FROM
              (pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"') IS NOT NULL)
           OR (has_lease AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indexrelid = pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"')
                  AND ix.indrelid = '"framework"."OutboxMessages"'::pg_catalog.regclass
                  AND ix.indisvalid AND ix.indisready AND ix.indislive
                  AND NOT ix.indisunique AND ix.indpred IS NULL AND ix.indnatts = 4
                  AND ix.indnkeyatts = 4
                  AND ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = ix.indrelid AND a.attnum = k.num
                      ORDER BY k.pos
                  ) = ARRAY['IsDead', 'ProcessedOnUtc', 'ClaimedUntilUtc', 'CreatedOnUtc']
           ))
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Eventing lease index and history disagree',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF sources_empty THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "identity"."OutboxMessages" AS src
        JOIN "framework"."OutboxMessages" AS dst ON src."Id" = dst."Id"
        WHERE src."Id" IS DISTINCT FROM dst."Id"
           OR src."CreatedOnUtc" IS DISTINCT FROM dst."CreatedOnUtc"
           OR src."Type" COLLATE pg_catalog."C" IS DISTINCT FROM dst."Type" COLLATE pg_catalog."C"
           OR src."Payload" COLLATE pg_catalog."C" IS DISTINCT FROM dst."Payload" COLLATE pg_catalog."C"
           OR src."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."TenantId" COLLATE pg_catalog."C"
           OR src."CorrelationId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."CorrelationId" COLLATE pg_catalog."C"
           OR src."ProcessedOnUtc" IS DISTINCT FROM dst."ProcessedOnUtc"
           OR src."RetryCount" IS DISTINCT FROM dst."RetryCount"
           OR src."LastError" COLLATE pg_catalog."C" IS DISTINCT FROM dst."LastError" COLLATE pg_catalog."C"
           OR src."IsDead" IS DISTINCT FROM dst."IsDead"
           OR src."NextRetryAt" IS DISTINCT FROM dst."NextRetryAt"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete or conflicting OutboxMessages transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        SELECT 1 FROM "identity"."InboxMessages" AS src
        JOIN "framework"."InboxMessages" AS dst ON src."Id" = dst."Id" AND src."HandlerName" = dst."HandlerName"
        WHERE src."Id" IS DISTINCT FROM dst."Id"
           OR src."EventType" COLLATE pg_catalog."C" IS DISTINCT FROM dst."EventType" COLLATE pg_catalog."C"
           OR src."HandlerName" COLLATE pg_catalog."C" IS DISTINCT FROM dst."HandlerName" COLLATE pg_catalog."C"
           OR src."ProcessedOnUtc" IS DISTINCT FROM dst."ProcessedOnUtc"
           OR src."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."TenantId" COLLATE pg_catalog."C"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete or conflicting InboxMessages transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    INSERT INTO "framework"."OutboxMessages" ("Id", "CreatedOnUtc", "Type", "Payload", "TenantId", "CorrelationId", "ProcessedOnUtc", "RetryCount", "LastError", "IsDead", "NextRetryAt")
    SELECT src."Id", src."CreatedOnUtc", src."Type", src."Payload", src."TenantId", src."CorrelationId", src."ProcessedOnUtc", src."RetryCount", src."LastError", src."IsDead", src."NextRetryAt"
    FROM "identity"."OutboxMessages" AS src
    WHERE NOT EXISTS (
        SELECT 1 FROM "framework"."OutboxMessages" AS dst WHERE src."Id" = dst."Id"
    );
    IF EXISTS (
        SELECT 1 FROM "identity"."OutboxMessages" AS src
        LEFT JOIN "framework"."OutboxMessages" AS dst ON src."Id" = dst."Id"
        WHERE dst."Id" IS NULL
           OR src."Id" IS DISTINCT FROM dst."Id"
           OR src."CreatedOnUtc" IS DISTINCT FROM dst."CreatedOnUtc"
           OR src."Type" COLLATE pg_catalog."C" IS DISTINCT FROM dst."Type" COLLATE pg_catalog."C"
           OR src."Payload" COLLATE pg_catalog."C" IS DISTINCT FROM dst."Payload" COLLATE pg_catalog."C"
           OR src."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."TenantId" COLLATE pg_catalog."C"
           OR src."CorrelationId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."CorrelationId" COLLATE pg_catalog."C"
           OR src."ProcessedOnUtc" IS DISTINCT FROM dst."ProcessedOnUtc"
           OR src."RetryCount" IS DISTINCT FROM dst."RetryCount"
           OR src."LastError" COLLATE pg_catalog."C" IS DISTINCT FROM dst."LastError" COLLATE pg_catalog."C"
           OR src."IsDead" IS DISTINCT FROM dst."IsDead"
           OR src."NextRetryAt" IS DISTINCT FROM dst."NextRetryAt"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete or conflicting OutboxMessages transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

DO $gs_transfer$
DECLARE
    has_eventing boolean;
    has_lease boolean;
    outbox_present boolean;
    inbox_present boolean;
    sources_empty boolean;
BEGIN
    IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Data transfer requires a fenced READ COMMITTED transaction';
    END IF;
    LOCK TABLE "public"."__EFMigrationsHistory", "identity"."OutboxMessages", "identity"."InboxMessages" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"public"."__EFMigrationsHistory"'::pg_catalog.regclass, ARRAY['MigrationId']),
        ('"identity"."OutboxMessages"'::pg_catalog.regclass, ARRAY['Id']),
        ('"identity"."InboxMessages"'::pg_catalog.regclass, ARRAY['Id', 'HandlerName'])) AS required(rel, pk)
        JOIN pg_catalog.pg_class AS r ON r.oid = required.rel
        WHERE r.relkind <> 'r' OR r.relpersistence <> 'p' OR r.relrowsecurity
           OR r.relispartition OR r.relhassubclass OR r.relhasrules
           OR EXISTS (
                SELECT 1 FROM pg_catalog.pg_trigger AS tr
                WHERE tr.tgrelid = r.oid AND NOT tr.tgisinternal
           )
           OR NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indrelid = r.oid AND ix.indisprimary AND ix.indisvalid
                  AND ix.indisready AND ix.indislive AND ix.indimmediate
                  AND required.pk = ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = r.oid AND a.attnum = k.num
                      WHERE k.pos <= ix.indnkeyatts
                      ORDER BY k.pos
                  )
           )
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected table visibility, behavior or primary key',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    SELECT EXISTS (SELECT 1 FROM "public"."__EFMigrationsHistory"
                   WHERE "MigrationId" COLLATE pg_catalog."C" = '20260807062955_EventingSchema'),
           EXISTS (SELECT 1 FROM "public"."__EFMigrationsHistory"
                   WHERE "MigrationId" COLLATE pg_catalog."C" = '20260807073222_OutboxClaimLease')
    INTO has_eventing, has_lease;
    outbox_present := pg_catalog.to_regclass('"framework"."OutboxMessages"') IS NOT NULL;
    inbox_present := pg_catalog.to_regclass('"framework"."InboxMessages"') IS NOT NULL;
    sources_empty := NOT EXISTS (SELECT 1 FROM "identity"."OutboxMessages")
                 AND NOT EXISTS (SELECT 1 FROM "identity"."InboxMessages");
    IF NOT has_eventing AND NOT has_lease AND NOT outbox_present AND NOT inbox_present
       AND pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"') IS NULL
       AND sources_empty THEN
        RETURN;
    END IF;
    IF NOT has_eventing OR NOT outbox_present OR NOT inbox_present THEN
        RAISE EXCEPTION USING MESSAGE = 'Identity retirement requires consistent local Eventing stores',
            HINT = 'Verify both source archives and apply Eventing on this same database before retrying.';
    END IF;
    LOCK TABLE "framework"."OutboxMessages", "framework"."InboxMessages" IN SHARE ROW EXCLUSIVE MODE NOWAIT;
    IF EXISTS (
        SELECT 1
        FROM (VALUES ('"framework"."OutboxMessages"'::pg_catalog.regclass, ARRAY['Id']),
        ('"framework"."InboxMessages"'::pg_catalog.regclass, ARRAY['Id', 'HandlerName'])) AS required(rel, pk)
        JOIN pg_catalog.pg_class AS r ON r.oid = required.rel
        WHERE r.relkind <> 'r' OR r.relpersistence <> 'p' OR r.relrowsecurity
           OR r.relispartition OR r.relhassubclass OR r.relhasrules
           OR EXISTS (
                SELECT 1 FROM pg_catalog.pg_trigger AS tr
                WHERE tr.tgrelid = r.oid AND NOT tr.tgisinternal
           )
           OR NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indrelid = r.oid AND ix.indisprimary AND ix.indisvalid
                  AND ix.indisready AND ix.indislive AND ix.indimmediate
                  AND required.pk = ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = r.oid AND a.attnum = k.num
                      WHERE k.pos <= ix.indnkeyatts
                      ORDER BY k.pos
                  )
           )
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unexpected table visibility, behavior or primary key',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        WITH expected AS (
            SELECT r.rel, field.name, field.kind, field.required
            FROM (VALUES
                ('"identity"."OutboxMessages"'::pg_catalog.regclass, FALSE),
                ('"framework"."OutboxMessages"'::pg_catalog.regclass, has_lease)
            ) AS r(rel, leased)
            CROSS JOIN (VALUES
                    ('Id', 'uuid', TRUE, FALSE),
                    ('CreatedOnUtc', 'timestamp with time zone', TRUE, FALSE),
                    ('Type', 'character varying(512)', TRUE, FALSE),
                    ('Payload', 'text', TRUE, FALSE),
                    ('TenantId', 'character varying(64)', FALSE, FALSE),
                    ('CorrelationId', 'character varying(128)', FALSE, FALSE),
                    ('ProcessedOnUtc', 'timestamp with time zone', FALSE, FALSE),
                    ('RetryCount', 'integer', TRUE, FALSE),
                    ('LastError', 'text', FALSE, FALSE),
                    ('IsDead', 'boolean', TRUE, FALSE),
                    ('NextRetryAt', 'timestamp with time zone', FALSE, FALSE),
                    ('ClaimedBy', 'character varying(128)', FALSE, TRUE),
                    ('ClaimedUntilUtc', 'timestamp with time zone', FALSE, TRUE)
            ) AS field(name, kind, required, lease_only)
            WHERE NOT field.lease_only OR r.leased
            UNION ALL
            SELECT r.rel, field.name, field.kind, field.required
            FROM (VALUES
                ('"identity"."InboxMessages"'::pg_catalog.regclass, FALSE),
                ('"framework"."InboxMessages"'::pg_catalog.regclass, has_lease)
            ) AS r(rel, leased)
            CROSS JOIN (VALUES
                    ('Id', 'uuid', TRUE, FALSE),
                    ('EventType', 'character varying(512)', TRUE, FALSE),
                    ('HandlerName', 'character varying(256)', TRUE, FALSE),
                    ('ProcessedOnUtc', 'timestamp with time zone', TRUE, FALSE),
                    ('TenantId', 'character varying(64)', FALSE, FALSE)
            ) AS field(name, kind, required, lease_only)
            WHERE NOT field.lease_only OR r.leased
        ), actual AS (
            SELECT a.attrelid, a.attname, a.attnotnull, a.atthasdef,
                   a.attgenerated, a.attidentity,
                   pg_catalog.format_type(a.atttypid, a.atttypmod) AS kind
            FROM pg_catalog.pg_attribute AS a
            WHERE a.attrelid IN (SELECT rel FROM expected)
              AND a.attnum > 0 AND NOT a.attisdropped
        )
        SELECT 1 FROM expected AS e
        FULL JOIN actual AS a ON e.rel = a.attrelid AND e.name COLLATE pg_catalog."C" = a.attname::pg_catalog.text
        WHERE e.rel IS NULL OR a.attrelid IS NULL OR e.kind COLLATE pg_catalog."C" <> a.kind
           OR e.required <> a.attnotnull OR a.atthasdef
           OR a.attgenerated <> '' OR a.attidentity <> ''
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Unrecognized Identity or Eventing message columns',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        SELECT 1
        WHERE has_lease IS DISTINCT FROM
              (pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"') IS NOT NULL)
           OR (has_lease AND NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_index AS ix
                WHERE ix.indexrelid = pg_catalog.to_regclass('"framework"."IX_OutboxMessages_Pending"')
                  AND ix.indrelid = '"framework"."OutboxMessages"'::pg_catalog.regclass
                  AND ix.indisvalid AND ix.indisready AND ix.indislive
                  AND NOT ix.indisunique AND ix.indpred IS NULL AND ix.indnatts = 4
                  AND ix.indnkeyatts = 4
                  AND ARRAY(
                      SELECT a.attname::pg_catalog.text
                      FROM pg_catalog.unnest(ix.indkey::pg_catalog.int2[])
                           WITH ORDINALITY AS k(num, pos)
                      JOIN pg_catalog.pg_attribute AS a
                        ON a.attrelid = ix.indrelid AND a.attnum = k.num
                      ORDER BY k.pos
                  ) = ARRAY['IsDead', 'ProcessedOnUtc', 'ClaimedUntilUtc', 'CreatedOnUtc']
           ))
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Eventing lease index and history disagree',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF sources_empty THEN RETURN; END IF;
    IF EXISTS (
        SELECT 1 FROM "identity"."InboxMessages" AS src
        JOIN "framework"."InboxMessages" AS dst ON src."Id" = dst."Id" AND src."HandlerName" = dst."HandlerName"
        WHERE src."Id" IS DISTINCT FROM dst."Id"
           OR src."EventType" COLLATE pg_catalog."C" IS DISTINCT FROM dst."EventType" COLLATE pg_catalog."C"
           OR src."HandlerName" COLLATE pg_catalog."C" IS DISTINCT FROM dst."HandlerName" COLLATE pg_catalog."C"
           OR src."ProcessedOnUtc" IS DISTINCT FROM dst."ProcessedOnUtc"
           OR src."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."TenantId" COLLATE pg_catalog."C"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete or conflicting InboxMessages transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    INSERT INTO "framework"."InboxMessages" ("Id", "EventType", "HandlerName", "ProcessedOnUtc", "TenantId")
    SELECT src."Id", src."EventType", src."HandlerName", src."ProcessedOnUtc", src."TenantId"
    FROM "identity"."InboxMessages" AS src
    WHERE NOT EXISTS (
        SELECT 1 FROM "framework"."InboxMessages" AS dst WHERE src."Id" = dst."Id" AND src."HandlerName" = dst."HandlerName"
    );
    IF EXISTS (
        SELECT 1 FROM "identity"."InboxMessages" AS src
        LEFT JOIN "framework"."InboxMessages" AS dst ON src."Id" = dst."Id" AND src."HandlerName" = dst."HandlerName"
        WHERE dst."Id" IS NULL
           OR src."Id" IS DISTINCT FROM dst."Id"
           OR src."EventType" COLLATE pg_catalog."C" IS DISTINCT FROM dst."EventType" COLLATE pg_catalog."C"
           OR src."HandlerName" COLLATE pg_catalog."C" IS DISTINCT FROM dst."HandlerName" COLLATE pg_catalog."C"
           OR src."ProcessedOnUtc" IS DISTINCT FROM dst."ProcessedOnUtc"
           OR src."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."TenantId" COLLATE pg_catalog."C"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete or conflicting InboxMessages transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
    IF EXISTS (
        SELECT 1 FROM "identity"."OutboxMessages" AS src
        LEFT JOIN "framework"."OutboxMessages" AS dst ON src."Id" = dst."Id"
        WHERE dst."Id" IS NULL
           OR src."Id" IS DISTINCT FROM dst."Id"
           OR src."CreatedOnUtc" IS DISTINCT FROM dst."CreatedOnUtc"
           OR src."Type" COLLATE pg_catalog."C" IS DISTINCT FROM dst."Type" COLLATE pg_catalog."C"
           OR src."Payload" COLLATE pg_catalog."C" IS DISTINCT FROM dst."Payload" COLLATE pg_catalog."C"
           OR src."TenantId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."TenantId" COLLATE pg_catalog."C"
           OR src."CorrelationId" COLLATE pg_catalog."C" IS DISTINCT FROM dst."CorrelationId" COLLATE pg_catalog."C"
           OR src."ProcessedOnUtc" IS DISTINCT FROM dst."ProcessedOnUtc"
           OR src."RetryCount" IS DISTINCT FROM dst."RetryCount"
           OR src."LastError" COLLATE pg_catalog."C" IS DISTINCT FROM dst."LastError" COLLATE pg_catalog."C"
           OR src."IsDead" IS DISTINCT FROM dst."IsDead"
           OR src."NextRetryAt" IS DISTINCT FROM dst."NextRetryAt"
    ) THEN
        RAISE EXCEPTION USING MESSAGE = 'Incomplete or conflicting OutboxMessages transfer',
            HINT = 'Stop writers. Use the version-matched offline operator procedure to archive, verify ownership and reconcile preserved originals before retrying.';
    END IF;
END;
$gs_transfer$;

DROP TABLE "identity"."InboxMessages" RESTRICT;

DROP TABLE "identity"."OutboxMessages" RESTRICT;
