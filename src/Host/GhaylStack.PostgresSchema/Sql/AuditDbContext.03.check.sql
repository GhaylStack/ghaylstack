DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'audit' AND c.relname = ANY(ARRAY['AuditRecords']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["e","pg_trgm"],["t","AuditRecords",true],["c","AuditRecords",1,"Id","uuid",false,"","",null,true],["c","AuditRecords",2,"OccurredAtUtc","timestamp with time zone",false,"","",null,true],["c","AuditRecords",3,"ReceivedAtUtc","timestamp with time zone",false,"","",null,true],["c","AuditRecords",4,"EventType","integer",false,"","",null,true],["c","AuditRecords",5,"Severity","smallint",false,"","",null,true],["c","AuditRecords",6,"TenantId","text",false,"","",null,true],["c","AuditRecords",7,"UserId","text",true,"","",null,true],["c","AuditRecords",8,"UserName","text",true,"","",null,true],["c","AuditRecords",9,"TraceId","text",true,"","",null,true],["c","AuditRecords",10,"SpanId","text",true,"","",null,true],["c","AuditRecords",11,"CorrelationId","text",true,"","",null,true],["c","AuditRecords",12,"RequestId","text",true,"","",null,true],["c","AuditRecords",13,"Source","text",true,"","",null,true],["c","AuditRecords",14,"Tags","bigint",false,"","",null,true],["c","AuditRecords",15,"PayloadJson","jsonb",false,"","",null,true],["k","AuditRecords","PK_AuditRecords","p",["Id"],null,true],["i","AuditRecords","PK_AuditRecords","btree",true,true,[["Id",0,"default"]],null,true],["i","AuditRecords","IX_AuditRecords_CorrelationId","btree",false,false,[["CorrelationId",0,"default"]],null,true],["i","AuditRecords","IX_AuditRecords_PayloadJson_gin","gin",false,false,[["PayloadJson",0,"jsonb_path_ops"]],null,true],["i","AuditRecords","IX_AuditRecords_Source_trgm","gin",false,false,[["Source",0,"gin_trgm_ops"]],null,true],["i","AuditRecords","IX_AuditRecords_Tenant_EventType_OccurredAt","btree",false,false,[["TenantId",0,"default"],["EventType",0,"default"],["OccurredAtUtc",3,"default"]],null,true],["i","AuditRecords","IX_AuditRecords_Tenant_OccurredAt","btree",false,false,[["TenantId",0,"default"],["OccurredAtUtc",3,"default"]],null,true],["i","AuditRecords","IX_AuditRecords_TraceId","btree",false,false,[["TraceId",0,"default"]],null,true],["i","AuditRecords","IX_AuditRecords_UserName_trgm","gin",false,false,[["UserName",0,"gin_trgm_ops"]],null,true]]$gs_expected$::pg_catalog.jsonb)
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
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('e', e.extname)
    FROM pg_catalog.pg_extension e WHERE e.extname = 'pg_trgm'
    )
    (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)
    UNION ALL
    (SELECT fact FROM actual EXCEPT ALL SELECT fact FROM expected)
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
